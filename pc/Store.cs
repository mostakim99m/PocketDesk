using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace PocketDesk
{
    public sealed class Device
    {
        public string Id = "", Name = "", Key = "";   // Key: protected for this Windows user (DPAPI), base64
        public long Added, LastSeen;

        public byte[] KeyBytes()
        {
            try { return ProtectedData.Unprotect(Convert.FromBase64String(Key), null, Store.Machine ? DataProtectionScope.LocalMachine : DataProtectionScope.CurrentUser); }
            catch (Exception) { return null; }
        }
        public void SetKey(byte[] k) { Key = Convert.ToBase64String(ProtectedData.Protect(k, null, Store.Machine ? DataProtectionScope.LocalMachine : DataProtectionScope.CurrentUser)); }
    }

    /// Settings and paired phones: %AppData%\PocketDesk\settings.json for the portable version, or
    /// %ProgramData%\PocketDesk\settings.json (only SYSTEM and administrators can open it) for the service's agent.
    public sealed class Store
    {
        public string PcId = "", Theme = "system";
        public int Port = 47290;
        public float VolumeBack = -1;   // the PC's speaker volume to put back after the phone listened (-1: nothing to put back)
        public int PrivacyLook = 2;   // the privacy screen's look: 1 a message saying who uses the PC, 2 a clock like a lock screen
        public bool ShowBar = true, Started, Privacy;   // Privacy: the privacy screen comes on by itself when a phone connects   // Started: has run once (Start with Windows is turned on then)
        public List<Device> Devices = new List<Device>();

        [ScriptIgnore] public static bool Machine;
        [ScriptIgnore] public static string UserDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PocketDesk"); } }
        [ScriptIgnore] public static string MachineDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PocketDesk"); } }
        [ScriptIgnore] public static string Dir { get { return Machine ? MachineDir : UserDir; } }
        [ScriptIgnore] static string File0 { get { return Path.Combine(Dir, "settings.json"); } }
        static readonly object gate = new object();
        [ScriptIgnore] public static object Lock { get { return gate; } }

        public static Store Load()
        {
            Store s = null;
            try { if (File.Exists(File0)) s = new JavaScriptSerializer().Deserialize<Store>(File.ReadAllText(File0)); } catch (Exception) { }
            if (s == null) s = new Store();
            if (s.Devices == null) s.Devices = new List<Device>();
            if (string.IsNullOrEmpty(s.PcId)) { s.PcId = Crypto.Hex(Crypto.Random(4)); s.Save(); }
            if (s.Port < 1024 || s.Port > 65535) s.Port = 47290;
            return s;
        }

        public void Save()
        {
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(Dir);
                    if (Machine) Lockdown(Dir);
                    string tmp = File0 + ".tmp";
                    File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this));
                    if (File.Exists(File0)) File.Replace(tmp, File0, null); else File.Move(tmp, File0);
                }
                catch (Exception) { }
            }
        }

        /// The keys in the agent's file can be read by any program running as this PC's SYSTEM: keep everyone else out.
        static void Lockdown(string dir)
        {
            try
            {
                var ds = new System.Security.AccessControl.DirectorySecurity();
                ds.SetAccessRuleProtection(true, false);
                foreach (var sid in new[] { System.Security.Principal.WellKnownSidType.LocalSystemSid, System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid })
                    ds.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(new System.Security.Principal.SecurityIdentifier(sid, null),
                        System.Security.AccessControl.FileSystemRights.FullControl,
                        System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit,
                        System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
                Directory.SetAccessControl(dir, ds);
            }
            catch (Exception) { }
        }

        public Device Find(string id) { lock (gate) return Devices.Find(d => d.Id == id); }
    }
}
