// Grip - Windows Core Audio (MMDevice API) through plain COM interop. No NuGet, no WinRT.
// Every public member is thread-safe, never throws, and releases every COM object it touches.
// Nothing is cached: each call creates its own enumerator on the calling thread and releases it
// before returning, so the same calls work from the WinForms STA thread and from MTA threads.
// The only writes in this file are IAudioEndpointVolume.SetMute in SetMicsMuted and
// IPolicyConfig.SetDefaultEndpoint in LeaveStreamDevices. Speaker volume and speaker mute are
// read-only here; the volume setters below exist only to keep the vtable order right.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

static class AudioCtl
{
    const int eRender = 0, eCapture = 1;            // EDataFlow
    const int eMultimedia = 1;                      // ERole (the device the taskbar volume shows)
    const uint DEVICE_STATE_ACTIVE = 0x1;
    const uint CLSCTX_ALL = 0x17;
    const uint STGM_READ = 0;
    const int S_OK = 0;
    const int E_NOTFOUND = unchecked((int)0x80070490);
    const ushort VT_LPWSTR = 31;

    static readonly Guid CLSID_MMDeviceEnumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
    static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
    static readonly Guid CLSID_PolicyConfigClient = new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");
    static readonly Guid PKEY_Device_FriendlyName_fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0");
    const uint PKEY_Device_FriendlyName_pid = 14;

    static readonly object gate = new object();
    static volatile string lastError;

    /// <summary>What went wrong in the most recent call (from any thread), or null if it succeeded.
    /// Diagnostics only, e.g. "SetMute on 'Microphone (USB)' failed (0x88890004)".</summary>
    public static string LastError { get { return lastError; } }

    /// <summary>Master volume of the default playback endpoint, 0..100, or -1 if unknown.</summary>
    public static int VolumePercent()
    {
        lock (gate)
        {
            lastError = null;
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            IAudioEndpointVolume vol = null;
            try
            {
                vol = DefaultRenderVolume(ref en, ref dev);
                if (vol == null) return -1;
                float level;
                int hr = vol.GetMasterVolumeLevelScalar(out level);
                if (hr < 0) { Fail("GetMasterVolumeLevelScalar on default playback device", hr); return -1; }
                if (float.IsNaN(level) || float.IsInfinity(level)) return -1;
                int pct = (int)Math.Round(level * 100.0);
                if (pct < 0) pct = 0;
                if (pct > 100) pct = 100;
                return pct;
            }
            catch (Exception ex) { Fail(ex); return -1; }
            finally { Release(vol); Release(dev); Release(en); }
        }
    }

    /// <summary>Mute state of the default playback endpoint, or null if unknown.</summary>
    public static bool? SpeakerMuted()
    {
        lock (gate)
        {
            lastError = null;
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            IAudioEndpointVolume vol = null;
            try
            {
                vol = DefaultRenderVolume(ref en, ref dev);
                if (vol == null) return null;
                bool muted;
                int hr = vol.GetMute(out muted);
                if (hr < 0) { Fail("GetMute on default playback device", hr); return null; }
                return muted;
            }
            catch (Exception ex) { Fail(ex); return null; }
            finally { Release(vol); Release(dev); Release(en); }
        }
    }

    /// <summary>Number of active capture endpoints (microphones), or -1 if they cannot be enumerated.</summary>
    public static int CaptureCount()
    {
        lock (gate)
        {
            lastError = null;
            try
            {
                int failures;
                return ForEachActiveCapture(null, out failures);
            }
            catch (Exception ex) { Fail(ex); return -1; }
        }
    }

    /// <summary>true if every active capture endpoint is muted; false if any is unmuted;
    /// null if there are none, they cannot be enumerated, or some could not be read and none
    /// was seen unmuted (so "all muted" is never claimed without reading every one).</summary>
    public static bool? MicsMuted()
    {
        lock (gate)
        {
            lastError = null;
            try
            {
                int unmuted = 0, failures;
                int n = ForEachActiveCapture(delegate(IMMDevice dev, int index)
                {
                    bool? m = ReadMute(dev, index);
                    if (!m.HasValue) return false;
                    if (!m.Value) unmuted++;
                    return true;
                }, out failures);
                if (n < 0) return null;
                if (unmuted > 0) return false;
                if (n == 0 || failures > 0) return null;
                return true;
            }
            catch (Exception ex) { Fail(ex); return null; }
        }
    }

    /// <summary>Sets mute on every active capture endpoint. Endpoints already in the requested state
    /// are only read, never written. Returns how many endpoints changed state, or -1 if the endpoints
    /// could not be enumerated or any one of them could not be read or set (the rest are still
    /// attempted; call MicsMuted() to see where things ended up, LastError for which one refused).</summary>
    public static int SetMicsMuted(bool mute)
    {
        lock (gate)
        {
            lastError = null;
            try
            {
                int changed = 0, failures;
                int n = ForEachActiveCapture(delegate(IMMDevice dev, int index)
                {
                    IAudioEndpointVolume vol = null;
                    try
                    {
                        vol = ActivateVolume(dev, index);
                        if (vol == null) return false;
                        bool current;
                        int hr = vol.GetMute(out current);
                        if (hr < 0) { Fail("GetMute on " + Label(dev, index), hr); return false; }
                        if (current == mute) return true;
                        Guid context = Guid.Empty;
                        hr = vol.SetMute(mute, ref context);
                        if (hr < 0) { Fail("SetMute on " + Label(dev, index), hr); return false; }
                        if (hr == S_OK) changed++;   // S_FALSE: it was already in that state by now
                        return true;
                    }
                    finally { Release(vol); }
                }, out failures);
                if (n < 0 || failures > 0) return -1;
                return changed;
            }
            catch (Exception ex) { Fail(ex); return -1; }
        }
    }

    /// <summary>Friendly names of the active capture endpoints, in enumeration order. Never null;
    /// empty if none or on error. A device whose name cannot be read appears as "(unknown device)".</summary>
    public static string[] MicNames()
    {
        lock (gate)
        {
            lastError = null;
            var names = new List<string>();
            try
            {
                int failures;
                ForEachActiveCapture(delegate(IMMDevice dev, int index)
                {
                    string name = dev == null ? null : FriendlyName(dev);
                    names.Add(name ?? "(unknown device)");
                    return name != null;
                }, out failures);
            }
            catch (Exception ex) { Fail(ex); }
            return names.ToArray();
        }
    }

    /// <summary>Name of Windows' default mic for each role (console, multimedia, communications); an
    /// entry is null where a role has none. Null if the audio service did not answer. Read-only.</summary>
    public static string[] DefaultMicNames()
    {
        lock (gate)
        {
            lastError = null;
            IMMDeviceEnumerator en = null;
            try
            {
                en = CreateEnumerator();
                if (en == null) return null;
                string[] ids, names;
                Defaults(en, eCapture, out ids, out names);
                return names;
            }
            catch (Exception ex) { Fail(ex); return null; }
            finally { Release(en); }
        }
    }

    /// <summary>After a stream: every default endpoint (mics and speakers, all three roles) whose name
    /// contains streamTag is moved off it. Mics go to the active mic whose name contains homeMic
    /// (null or empty = leave the mics alone); speakers go to whichever role's default is not the
    /// stream device, console first. Returns what changed ("" = nothing needed), or null if either
    /// half failed (LastError says which, and what the other half did).</summary>
    public static string LeaveStreamDevices(string streamTag, string homeMic)
    {
        lock (gate)
        {
            lastError = null;
            IMMDeviceEnumerator en = null;
            var done = new List<string>();
            try
            {
                en = CreateEnumerator();
                if (en == null) return null;
                string[] ids, names;
                var failed = new List<string>();     // the mic and speaker halves run independently

                Defaults(en, eCapture, out ids, out names);
                if (!string.IsNullOrEmpty(homeMic) && AnyHas(names, streamTag))
                {
                    string homeId, homeName;
                    lastError = null;
                    if (!FindActive(en, eCapture, homeMic, streamTag, out homeId, out homeName))
                        failed.Add(lastError ?? "no connected mic matches '" + homeMic + "'");
                    else
                    {
                        bool ok = true;
                        for (int r = 0; r < 3; r++)
                            if (Has(names[r], streamTag) && !SetDefault(homeId, r)) { failed.Add("mic: " + lastError); ok = false; break; }
                        if (ok) done.Add("mic " + homeName);
                    }
                }

                Defaults(en, eRender, out ids, out names);
                if (AnyHas(names, streamTag))
                {
                    int donor = -1;
                    for (int r = 0; r < 3 && donor < 0; r++)
                        if (ids[r] != null && !Has(names[r], streamTag)) donor = r;
                    if (donor < 0) failed.Add("speakers: every role is on " + names[0] + ", pick yours in Sound settings");
                    else
                    {
                        bool ok = true;
                        for (int r = 0; r < 3; r++)
                            if (Has(names[r], streamTag) && !SetDefault(ids[donor], r)) { failed.Add("speakers: " + lastError); ok = false; break; }
                        if (ok) done.Add("speakers " + names[donor]);
                    }
                }

                if (failed.Count > 0)
                {
                    lastError = string.Join("; ", failed.ToArray()) + (done.Count > 0 ? " (did: " + string.Join(", ", done.ToArray()) + ")" : "");
                    return null;
                }
                lastError = null;
                return string.Join(", ", done.ToArray());
            }
            catch (Exception ex) { Fail(ex); return null; }
            finally { Release(en); }
        }
    }

    // ---- helpers (all called with the gate held) ----

    static bool Has(string name, string tag)
    {
        return name != null && !string.IsNullOrEmpty(tag) && name.IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static bool AnyHas(string[] names, string tag)
    {
        foreach (string n in names) if (Has(n, tag)) return true;
        return false;
    }

    // Default endpoint id and name for each ERole (console, multimedia, communications); null where none.
    static void Defaults(IMMDeviceEnumerator en, int flow, out string[] ids, out string[] names)
    {
        ids = new string[3];
        names = new string[3];
        for (int r = 0; r < 3; r++)
        {
            IMMDevice dev = null;
            try
            {
                if (en.GetDefaultAudioEndpoint(flow, r, out dev) < 0 || dev == null) continue;
                ids[r] = Id(dev);
                names[r] = FriendlyName(dev);
            }
            finally { Release(dev); }
        }
    }

    // First active endpoint whose name contains want and not avoid.
    static bool FindActive(IMMDeviceEnumerator en, int flow, string want, string avoid, out string id, out string name)
    {
        id = null;
        name = null;
        IMMDeviceCollection col = null;
        try
        {
            int hr = en.EnumAudioEndpoints(flow, DEVICE_STATE_ACTIVE, out col);
            if (hr < 0 || col == null) { Fail("EnumAudioEndpoints", hr); return false; }
            uint count;
            if (col.GetCount(out count) < 0) return false;
            for (uint i = 0; i < count; i++)
            {
                IMMDevice dev = null;
                try
                {
                    if (col.Item(i, out dev) < 0 || dev == null) continue;
                    string n = FriendlyName(dev);
                    if (!Has(n, want) || Has(n, avoid)) continue;
                    string d = Id(dev);
                    if (d == null) continue;
                    id = d;
                    name = n;
                    return true;
                }
                finally { Release(dev); }
            }
            return false;
        }
        finally { Release(col); }
    }

    static string Id(IMMDevice dev)
    {
        IntPtr p = IntPtr.Zero;
        try
        {
            if (dev.GetId(out p) < 0 || p == IntPtr.Zero) return null;
            return Marshal.PtrToStringUni(p);
        }
        catch { return null; }
        finally { if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p); }
    }

    // IPolicyConfig is undocumented but stable since Windows 7; it is what the Sound control panel uses.
    static bool SetDefault(string id, int role)
    {
        object o = null;
        try
        {
            Type t = Type.GetTypeFromCLSID(CLSID_PolicyConfigClient, false);
            if (t == null) { lastError = "PolicyConfig is not registered"; return false; }
            o = Activator.CreateInstance(t);
            var pc = o as IPolicyConfig;
            if (pc == null) { lastError = "PolicyConfig does not expose IPolicyConfig"; return false; }
            int hr = pc.SetDefaultEndpoint(id, role);
            if (hr < 0) { Fail("SetDefaultEndpoint(role " + role + ")", hr); return false; }
            return true;
        }
        catch (Exception ex) { Fail(ex); return false; }
        finally { Release(o); }
    }

    delegate bool DeviceVisitor(IMMDevice dev, int index);   // return false = this device failed

    // Visits each active capture endpoint (dev is null if it could not be fetched) and releases it
    // afterwards. Returns the endpoint count, or -1 if they could not be enumerated. failures counts
    // endpoints that could not be fetched, whose visitor returned false, or whose visitor threw.
    static int ForEachActiveCapture(DeviceVisitor visit, out int failures)
    {
        failures = 0;
        IMMDeviceEnumerator en = null;
        IMMDeviceCollection col = null;
        try
        {
            en = CreateEnumerator();
            if (en == null) return -1;
            int hr = en.EnumAudioEndpoints(eCapture, DEVICE_STATE_ACTIVE, out col);
            if (hr < 0 || col == null) { Fail("EnumAudioEndpoints(capture)", hr); return -1; }
            uint count;
            hr = col.GetCount(out count);
            if (hr < 0) { Fail("IMMDeviceCollection.GetCount", hr); return -1; }
            if (visit == null) return (int)count;
            for (uint i = 0; i < count; i++)
            {
                IMMDevice dev = null;
                try
                {
                    hr = col.Item(i, out dev);
                    if (hr < 0 || dev == null) { Fail("IMMDeviceCollection.Item(" + i + ")", hr); dev = null; }
                    if (!visit(dev, (int)i) || dev == null) failures++;
                }
                catch (Exception ex) { Fail(ex); failures++; }
                finally { Release(dev); }
            }
            return (int)count;
        }
        catch (Exception ex) { Fail(ex); return -1; }
        finally { Release(col); Release(en); }
    }

    // Opens the default playback endpoint's volume control. On return en/dev/vol hold whatever was
    // obtained; the caller releases all three in its finally.
    static IAudioEndpointVolume DefaultRenderVolume(ref IMMDeviceEnumerator en, ref IMMDevice dev)
    {
        en = CreateEnumerator();
        if (en == null) return null;
        int hr = en.GetDefaultAudioEndpoint(eRender, eMultimedia, out dev);
        if (hr < 0 || dev == null)
        {
            if (hr == E_NOTFOUND) lastError = "no default playback device";
            else Fail("GetDefaultAudioEndpoint(render)", hr);
            return null;
        }
        return ActivateVolume(dev, -1);
    }

    static IMMDeviceEnumerator CreateEnumerator()
    {
        object o = null;
        try
        {
            Type t = Type.GetTypeFromCLSID(CLSID_MMDeviceEnumerator, false);
            if (t == null) { lastError = "MMDeviceEnumerator is not registered"; return null; }
            o = Activator.CreateInstance(t);
            var en = o as IMMDeviceEnumerator;
            if (en == null) { lastError = "MMDeviceEnumerator does not expose IMMDeviceEnumerator"; Release(o); }
            return en;
        }
        catch (Exception ex) { Fail(ex); Release(o); return null; }
    }

    // index: capture endpoint index for messages, or -1 for the default playback device.
    static IAudioEndpointVolume ActivateVolume(IMMDevice dev, int index)
    {
        if (dev == null) return null;
        object o = null;
        try
        {
            Guid iid = IID_IAudioEndpointVolume;
            int hr = dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out o);
            if (hr < 0 || o == null) { Fail("Activate(IAudioEndpointVolume) on " + Label(dev, index), hr); Release(o); return null; }
            var vol = o as IAudioEndpointVolume;
            if (vol == null) { lastError = Label(dev, index) + " has no IAudioEndpointVolume"; Release(o); }
            return vol;
        }
        catch (Exception ex) { Fail(ex); Release(o); return null; }
    }

    static bool? ReadMute(IMMDevice dev, int index)
    {
        if (dev == null) return null;
        IAudioEndpointVolume vol = null;
        try
        {
            vol = ActivateVolume(dev, index);
            if (vol == null) return null;
            bool muted;
            int hr = vol.GetMute(out muted);
            if (hr < 0) { Fail("GetMute on " + Label(dev, index), hr); return null; }
            return muted;
        }
        catch (Exception ex) { Fail(ex); return null; }
        finally { Release(vol); }
    }

    static string FriendlyName(IMMDevice dev)
    {
        IPropertyStore store = null;
        var pv = new PropVariant();
        bool clear = false;
        try
        {
            int hr = dev.OpenPropertyStore(STGM_READ, out store);
            if (hr < 0 || store == null) return null;
            var key = new PropertyKey();
            key.fmtid = PKEY_Device_FriendlyName_fmtid;
            key.pid = PKEY_Device_FriendlyName_pid;
            hr = store.GetValue(ref key, out pv);
            if (hr < 0) return null;
            clear = true;
            if (pv.vt != VT_LPWSTR || pv.p == IntPtr.Zero) return null;
            return Marshal.PtrToStringUni(pv.p);
        }
        catch { return null; }
        finally
        {
            if (clear) { try { PropVariantClear(ref pv); } catch (Exception fx) { Fault.Note("audio PropVariantClear", fx); } }
            Release(store);
        }
    }

    static string Label(IMMDevice dev, int index)
    {
        string name = dev == null ? null : FriendlyName(dev);
        if (name != null) return "'" + name + "'";
        return index < 0 ? "default playback device" : "capture device #" + index;
    }

    static void Fail(string what, int hr)
    {
        lastError = what + " failed (0x" + hr.ToString("X8") + ")";
    }

    static void Fail(Exception ex)
    {
        try { lastError = ex.GetType().Name + ": " + ex.Message; } catch { }   // reading a dying COM error can throw too; lastError keeps its old text
    }

    static void Release(object o)
    {
        if (o == null) return;
        try { if (Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); } catch (Exception fx) { Fault.Note("audio release", fx); }
    }

    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant pvar);

    // ---- COM declarations (Windows SDK mmdeviceapi.h, propsys.h, endpointvolume.h) ----
    // Method order is the vtable order; do not reorder, remove, or "tidy" any of them.

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey { public Guid fmtid; public uint pid; }

    // PROPVARIANT: 16 bytes on x86, 24 on x64. Only vt and the first pointer are read.
    [StructLayout(LayoutKind.Sequential)]
    struct PropVariant { public ushort vt, r1, r2, r3; public IntPtr p; public IntPtr p2; }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IMMDeviceCollection ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr pClient);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr pClient);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint pcDevices);
        [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        [PreserveSig] int OpenPropertyStore(uint stgmAccess, out IPropertyStore ppProperties);
        [PreserveSig] int GetId(out IntPtr ppstrId);          // caller frees with CoTaskMemFree
        [PreserveSig] int GetState(out uint pdwState);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PropertyKey pkey);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant pv);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant propvar);   // never called
        [PreserveSig] int Commit();                                                  // never called
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr pNotify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr pNotify);
        [PreserveSig] int GetChannelCount(out uint pnChannelCount);
        [PreserveSig] int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);              // never called
        [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);          // never called
        [PreserveSig] int GetMasterVolumeLevel(out float pfLevelDB);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
        [PreserveSig] int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);      // never called
        [PreserveSig] int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);  // never called
        [PreserveSig] int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        [PreserveSig] int GetVolumeStepInfo(out uint pnStep, out uint pnStepCount);
        [PreserveSig] int VolumeStepUp(ref Guid pguidEventContext);     // never called
        [PreserveSig] int VolumeStepDown(ref Guid pguidEventContext);   // never called
        [PreserveSig] int QueryHardwareSupport(out uint pdwHardwareSupportMask);
        [PreserveSig] int GetVolumeRange(out float pflVolumeMindB, out float pflVolumeMaxdB, out float pflVolumeIncrementdB);
    }

    // Undocumented (Windows 7+). Only SetDefaultEndpoint is called; the rest keep the vtable order.
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr ppFormat);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int bDefault, IntPtr ppFormat);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr pEndpointFormat, IntPtr pMixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, int bDefault, IntPtr pDefault, IntPtr pMinimum);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr pPeriod);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr pMode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr pMode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, IntPtr pv);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, IntPtr pv);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
    }
}
