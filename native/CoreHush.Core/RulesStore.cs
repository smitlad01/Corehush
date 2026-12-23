using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace CoreHush.Core
{
    public sealed class RulesStore
    {
        private readonly object _sync = new object();
        private readonly string _workspaceRulesPath;
        private readonly string _appDataRulesPath;
        private RuleSet _lastGoodRules;
        private bool _lastReadFailed;
        private string _lastError;
        private string _lastCorruptPath;
        private string _lastLoadedJson;
        private DateTime _lastLoadedWriteUtc;
        private List<FileSystemWatcher> _watchers = new List<FileSystemWatcher>();

        public event EventHandler ExternalRulesChanged;

        public string WorkspaceRulesPath { get { return _workspaceRulesPath; } }
        public string AppDataRulesPath { get { return _appDataRulesPath; } }
        public bool IsReadOnly { get { lock (_sync) { return _lastReadFailed; } } }
        public string LastError { get { lock (_sync) { return _lastError; } } }
        public string CorruptFilePath { get { lock (_sync) { return _lastCorruptPath; } } }

        public RulesStore(string baseDir)
        {
            string dataDir = Environment.GetEnvironmentVariable("EH_DATA_DIR");
            if (!string.IsNullOrEmpty(dataDir))
            {
                string resolved = Path.GetFullPath(dataDir);
                _workspaceRulesPath = Path.Combine(resolved, "rules.json");
                _appDataRulesPath = Path.Combine(resolved, "appdata-rules.json");
            }
            else
            {
                string effectiveBase = ResolveRulesBaseDir(baseDir);
                _workspaceRulesPath = Path.Combine(effectiveBase, "rules.json");
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                _appDataRulesPath = Path.Combine(localAppData, "AutoEfficiencyWatcher", "rules.json");
            }
        }

        public static string ResolveRulesBaseDir(string exeDir)
        {
            string dir = string.IsNullOrEmpty(exeDir) ? AppDomain.CurrentDomain.BaseDirectory : exeDir;
            string direct = Path.Combine(dir, "rules.json");
            if (File.Exists(direct)) return dir;
            try
            {
                DirectoryInfo parent = Directory.GetParent(dir.TrimEnd('\\', '/'));
                if (parent != null && File.Exists(Path.Combine(parent.FullName, "rules.json")))
                {
                    return parent.FullName;
                }
            }
            catch { }
            return dir;
        }

        public void StartWatching()
        {
            lock (_sync)
            {
                StopWatching();
                TryWatchFile(_workspaceRulesPath);
                string dir1 = Path.GetDirectoryName(_workspaceRulesPath);
                string dir2 = Path.GetDirectoryName(_appDataRulesPath);
                if (!string.Equals(dir1, dir2, StringComparison.OrdinalIgnoreCase))
                {
                    TryWatchFile(_appDataRulesPath);
                }
            }
        }

        private void TryWatchFile(string filePath)
        {
            try
            {
                string dir = Path.GetDirectoryName(filePath);
                string fileName = Path.GetFileName(filePath);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;

                FileSystemWatcher fsw = new FileSystemWatcher(dir, fileName);
                fsw.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size;
                FileSystemEventHandler handler = delegate(object s, FileSystemEventArgs e)
                {
                    EventHandler evt = ExternalRulesChanged;
                    if (evt != null) evt(this, EventArgs.Empty);
                };
                fsw.Changed += handler;
                fsw.Created += handler;
                fsw.Renamed += delegate(object s, RenamedEventArgs e)
                {
                    EventHandler evt = ExternalRulesChanged;
                    if (evt != null) evt(this, EventArgs.Empty);
                };
                fsw.EnableRaisingEvents = true;
                _watchers.Add(fsw);
            }
            catch
            {
                // Ignore watch errors on non-existent or restricted directories
            }
        }

        public void StopWatching()
        {
            lock (_sync)
            {
                for (int i = 0; i < _watchers.Count; i++)
                {
                    try { _watchers[i].Dispose(); } catch { }
                }
                _watchers.Clear();
            }
        }

        public string GetActiveRulesPath()
        {
            bool hasWs = File.Exists(_workspaceRulesPath);
            bool hasAd = File.Exists(_appDataRulesPath);
            if (hasWs && hasAd)
            {
                DateTime wsTime = File.GetLastWriteTimeUtc(_workspaceRulesPath);
                DateTime adTime = File.GetLastWriteTimeUtc(_appDataRulesPath);
                return adTime > wsTime ? _appDataRulesPath : _workspaceRulesPath;
            }
            if (hasAd) return _appDataRulesPath;
            if (hasWs) return _workspaceRulesPath;
            return _workspaceRulesPath;
        }

        public RuleSet Load()
        {
            lock (_sync)
            {
                string target = GetActiveRulesPath();
                if (!File.Exists(target))
                {
                    _lastReadFailed = false;
                    _lastError = null;
                    _lastCorruptPath = null;
                    _lastLoadedJson = null;
                    _lastLoadedWriteUtc = DateTime.MinValue;
                    RuleSet defaults = CreateDefaultRules();
                    _lastGoodRules = defaults.Clone();
                    return defaults;
                }

                try
                {
                    string json = File.ReadAllText(target, Encoding.UTF8);
                    DateTime writeUtc = File.GetLastWriteTimeUtc(target);
                    RuleSet parsed = DeserializeRuleSet(json);
                    _lastGoodRules = parsed.Clone();
                    _lastReadFailed = false;
                    _lastError = null;
                    _lastCorruptPath = null;
                    _lastLoadedJson = json;
                    _lastLoadedWriteUtc = writeUtc;
                    return parsed;
                }
                catch (Exception ex)
                {
                    _lastReadFailed = true;
                    _lastError = ex.Message;
                    _lastCorruptPath = target;
                    try
                    {
                        string bak = target + ".bak";
                        File.Copy(target, bak, true);
                    }
                    catch { }
                    if (_lastGoodRules != null)
                    {
                        return _lastGoodRules.Clone();
                    }
                    return CreateDefaultRules();
                }
            }
        }

        // Re-reads before writing so external edits aren't clobbered; refuses overwrite if corrupt.
        public bool TryMutate(Action<RuleSet> mutator, out string error)
        {
            error = null;
            lock (_sync)
            {
                RuleSet current = Load();
                if (_lastReadFailed)
                {
                    error = "rules.json is unreadable (" + (_lastError ?? "parse error") + "). Refusing to overwrite.";
                    return false;
                }

                RuleSet updated = current.Clone();
                mutator(updated);
                NormalizeInPlace(updated);

                string json = SerializeRuleSet(updated);
                bool wsOk = WriteAtomic(_workspaceRulesPath, json, out error);
                string adErr = null;
                bool adOk = WriteAtomic(_appDataRulesPath, json, out adErr);

                if (!wsOk && !adOk)
                {
                    error = string.IsNullOrEmpty(error) ? adErr : (string.IsNullOrEmpty(adErr) ? error : (error + " / " + adErr));
                    return false;
                }

                _lastGoodRules = updated.Clone();
                _lastLoadedJson = json;
                try
                {
                    _lastLoadedWriteUtc = File.GetLastWriteTimeUtc(GetActiveRulesPath());
                }
                catch { }
                // Surface partial mirror sync failure as warning error text while preserving active write success.
                error = !wsOk ? ("Workspace copy failed: " + error) : (!adOk ? ("AppData copy failed: " + adErr) : null);
                return true;
            }
        }

        public bool Save(RuleSet rules, out string error)
        {
            return TryMutate(delegate(RuleSet copy)
            {
                copy.Efficiency = new List<string>(rules.Efficiency ?? new List<string>());
                copy.Normal = new List<string>(rules.Normal ?? new List<string>());
                copy.AutoKillOnClose = new List<string>(rules.AutoKillOnClose ?? new List<string>());
                copy.BanFromBackground = new List<string>(rules.BanFromBackground ?? new List<string>());
                copy.RamLimits = new Dictionary<string, int>(rules.RamLimits ?? new Dictionary<string, int>(), StringComparer.OrdinalIgnoreCase);
                copy.RamLimitEnforce = new Dictionary<string, bool>(rules.RamLimitEnforce ?? new Dictionary<string, bool>(), StringComparer.OrdinalIgnoreCase);
                copy.ExtraFields = new Dictionary<string, object>(rules.ExtraFields ?? new Dictionary<string, object>(), StringComparer.Ordinal);
            }, out error);
        }

        private static bool WriteAtomic(string filePath, string content, out string error)
        {
            error = null;
            string tmp = null;
            try
            {
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                tmp = filePath + ".tmp." + System.Diagnostics.Process.GetCurrentProcess().Id.ToString();
                File.WriteAllText(tmp, content, new UTF8Encoding(false));
                if (File.Exists(filePath))
                {
                    string bak = filePath + ".bak";
                    try
                    {
                        File.Replace(tmp, filePath, bak, true);
                    }
                    catch
                    {
                        File.Copy(filePath, bak, true);
                        File.Delete(filePath);
                        try
                        {
                            File.Move(tmp, filePath);
                        }
                        catch
                        {
                            if (File.Exists(bak) && !File.Exists(filePath))
                            {
                                try { File.Copy(bak, filePath, true); } catch { }
                            }
                            throw;
                        }
                    }
                }
                else
                {
                    File.Move(tmp, filePath);
                }
                return true;
            }
            catch (Exception ex)
            {
                if (!string.IsNullOrEmpty(tmp))
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
                error = ex.Message;
                return false;
            }
        }

        public static RuleSet CreateDefaultRules()
        {
            RuleSet r = new RuleSet();
            r.Normal.Add("chrome");
            r.Normal.Add("brave");
            return r;
        }

        public static RuleSet DeserializeRuleSet(string json)
        {
            if (string.IsNullOrEmpty(json) || json.Trim().Length == 0)
            {
                throw new InvalidDataException("Empty JSON");
            }
            JavaScriptSerializer ser = new JavaScriptSerializer();
            Dictionary<string, object> root = ser.Deserialize<Dictionary<string, object>>(json);
            if (root == null)
            {
                throw new InvalidDataException("Root JSON must be an object");
            }

            RuleSet rules = new RuleSet();
            foreach (KeyValuePair<string, object> kvp in root)
            {
                string k = kvp.Key;
                if (string.Equals(k, "efficiency", StringComparison.OrdinalIgnoreCase))
                {
                    rules.Efficiency = ParseStringList(kvp.Value);
                }
                else if (string.Equals(k, "normal", StringComparison.OrdinalIgnoreCase))
                {
                    rules.Normal = ParseStringList(kvp.Value);
                }
                else if (string.Equals(k, "auto_kill_on_close", StringComparison.OrdinalIgnoreCase))
                {
                    rules.AutoKillOnClose = ParseStringList(kvp.Value);
                }
                else if (string.Equals(k, "ban_from_background", StringComparison.OrdinalIgnoreCase))
                {
                    rules.BanFromBackground = ParseStringList(kvp.Value);
                }
                else if (string.Equals(k, "ram_limits", StringComparison.OrdinalIgnoreCase))
                {
                    rules.RamLimits = ParseRamLimits(kvp.Value);
                }
                else if (string.Equals(k, "ram_limit_enforce", StringComparison.OrdinalIgnoreCase))
                {
                    rules.RamLimitEnforce = ParseRamLimitEnforce(kvp.Value);
                }
                else
                {
                    rules.ExtraFields[k] = kvp.Value;
                }
            }

            NormalizeInPlace(rules);
            return rules;
        }

        public static void NormalizeInPlace(RuleSet rules)
        {
            if (rules == null) return;
            rules.Efficiency = Deduplicate(rules.Efficiency);
            rules.Normal = Deduplicate(rules.Normal);
            rules.AutoKillOnClose = Deduplicate(rules.AutoKillOnClose);
            rules.BanFromBackground = Deduplicate(rules.BanFromBackground);

            Dictionary<string, int> cleanLimits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (rules.RamLimits != null)
            {
                foreach (KeyValuePair<string, int> kvp in rules.RamLimits)
                {
                    string key = RuleMatcher.NormalizeRuleTarget(kvp.Key);
                    if (!string.IsNullOrEmpty(key) && kvp.Value >= 64)
                    {
                        cleanLimits[key] = kvp.Value;
                    }
                }
            }
            rules.RamLimits = cleanLimits;

            Dictionary<string, bool> cleanEnforce = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            if (rules.RamLimitEnforce != null)
            {
                foreach (KeyValuePair<string, bool> kvp in rules.RamLimitEnforce)
                {
                    string key = RuleMatcher.NormalizeRuleTarget(kvp.Key);
                    if (!string.IsNullOrEmpty(key) && kvp.Value)
                    {
                        cleanEnforce[key] = true;
                    }
                }
            }
            rules.RamLimitEnforce = cleanEnforce;
        }

        public static string SerializeRuleSet(RuleSet rules)
        {
            Dictionary<string, object> root = new Dictionary<string, object>(StringComparer.Ordinal);
            root["efficiency"] = rules.Efficiency ?? new List<string>();
            root["normal"] = rules.Normal ?? new List<string>();
            root["auto_kill_on_close"] = rules.AutoKillOnClose ?? new List<string>();
            root["ban_from_background"] = rules.BanFromBackground ?? new List<string>();
            root["ram_limits"] = rules.RamLimits ?? new Dictionary<string, int>();
            root["ram_limit_enforce"] = rules.RamLimitEnforce ?? new Dictionary<string, bool>();

            if (rules.ExtraFields != null)
            {
                foreach (KeyValuePair<string, object> kvp in rules.ExtraFields)
                {
                    if (!root.ContainsKey(kvp.Key))
                    {
                        root[kvp.Key] = kvp.Value;
                    }
                }
            }

            JavaScriptSerializer ser = new JavaScriptSerializer();
            return PrettyPrintJson(ser.Serialize(root));
        }

        private static List<string> Deduplicate(List<string> raw)
        {
            List<string> result = new List<string>();
            if (raw == null) return result;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string s in raw)
            {
                string val = RuleMatcher.NormalizeRuleTarget(s);
                if (!string.IsNullOrEmpty(val) && seen.Add(val))
                {
                    result.Add(val);
                }
            }
            return result;
        }

        private static List<string> ParseStringList(object raw)
        {
            List<string> result = new List<string>();
            IEnumerable items = raw as IEnumerable;
            if (items == null || raw is string) return result;
            foreach (object item in items)
            {
                if (item == null) continue;
                string s = RuleMatcher.NormalizeRuleTarget(item.ToString());
                if (!string.IsNullOrEmpty(s)) result.Add(s);
            }
            return result;
        }

        private static Dictionary<string, int> ParseRamLimits(object raw)
        {
            Dictionary<string, int> result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, object> map = raw as Dictionary<string, object>;
            if (map == null) return result;
            foreach (KeyValuePair<string, object> kvp in map)
            {
                string key = RuleMatcher.NormalizeRuleTarget(kvp.Key);
                if (string.IsNullOrEmpty(key) || kvp.Value == null) continue;
                double d;
                if (double.TryParse(kvp.Value.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out d))
                {
                    int mb = (int)Math.Round(d);
                    if (mb >= 64) result[key] = mb;
                }
            }
            return result;
        }

        private static Dictionary<string, bool> ParseRamLimitEnforce(object raw)
        {
            Dictionary<string, bool> result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, object> map = raw as Dictionary<string, object>;
            if (map == null) return result;
            foreach (KeyValuePair<string, object> kvp in map)
            {
                string key = RuleMatcher.NormalizeRuleTarget(kvp.Key);
                if (string.IsNullOrEmpty(key) || kvp.Value == null) continue;
                if (kvp.Value is bool && (bool)kvp.Value)
                {
                    result[key] = true;
                }
            }
            return result;
        }

        private static string PrettyPrintJson(string json)
        {
            StringBuilder sb = new StringBuilder(json.Length + 128);
            bool inQuotes = false;
            int indent = 0;
            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (ch == '"' && (i == 0 || json[i - 1] != '\\'))
                {
                    inQuotes = !inQuotes;
                    sb.Append(ch);
                    continue;
                }
                if (inQuotes)
                {
                    sb.Append(ch);
                    continue;
                }
                switch (ch)
                {
                    case '{':
                    case '[':
                        sb.Append(ch);
                        if (i + 1 < json.Length && (json[i + 1] == '}' || json[i + 1] == ']'))
                        {
                            sb.Append(json[++i]);
                        }
                        else
                        {
                            indent++;
                            sb.Append("\r\n");
                            sb.Append(' ', indent * 2);
                        }
                        break;
                    case '}':
                    case ']':
                        indent = Math.Max(0, indent - 1);
                        sb.Append("\r\n");
                        sb.Append(' ', indent * 2);
                        sb.Append(ch);
                        break;
                    case ',':
                        sb.Append(ch);
                        sb.Append("\r\n");
                        sb.Append(' ', indent * 2);
                        break;
                    case ':':
                        sb.Append(": ");
                        break;
                    default:
                        if (!char.IsWhiteSpace(ch)) sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }
    }

    public static class UiPrefsStore
    {
        public static string GetPrefsPath()
        {
            string dataDir = Environment.GetEnvironmentVariable("EH_DATA_DIR");
            if (!string.IsNullOrEmpty(dataDir))
            {
                return Path.Combine(Path.GetFullPath(dataDir), "ui.json");
            }
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "CoreHushNative", "ui.json");
        }

        public static UiPreferences Load()
        {
            string path = GetPrefsPath();
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    UiPreferences prefs = ser.Deserialize<UiPreferences>(json);
                    if (prefs != null) return prefs;
                }
            }
            catch { }
            return new UiPreferences();
        }

        public static void Save(UiPreferences prefs)
        {
            try
            {
                string path = GetPrefsPath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                JavaScriptSerializer ser = new JavaScriptSerializer();
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, ser.Serialize(prefs), new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                File.Move(tmp, path);
            }
            catch { }
        }
    }
}
