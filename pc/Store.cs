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
            try { return ProtectedData.Unprotect(Convert.FromBase64String(Key), null, DataProtectionScope.CurrentUser); }
            catch (Exception) { return null; }
        }
        public void SetKey(byte[] k) { Key = Convert.ToBase64String(ProtectedData.Protect(k, null, DataProtectionScope.CurrentUser)); }
    }

    /// Settings and paired phones in %AppData%\PocketDesk\settings.json.
    public sealed class Store
    {
        public string PcId = "", Theme = "system";
        public int Port = 47290;
        public bool ShowBar = true, Started;   // Started: has run once (Start with Windows is turned on then)
        public List<Device> Devices = new List<Device>();

        [ScriptIgnore] public static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PocketDesk"); } }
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
                    string tmp = File0 + ".tmp";
                    File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this));
                    if (File.Exists(File0)) File.Replace(tmp, File0, null); else File.Move(tmp, File0);
                }
                catch (Exception) { }
            }
        }

        public Device Find(string id) { lock (gate) return Devices.Find(d => d.Id == id); }
    }
}
