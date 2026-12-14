using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Extensions.Configuration;

namespace HamaStudio.Helpers
{
    /// <summary>
    /// Đọc cấu hình nhạy cảm (không công khai trên GitHub).
    /// Thứ tự ưu tiên: file .env (nếu có) -> Biến môi trường (Docker / hệ điều hành) -> appsettings.json.
    /// Tự nạp lại khi file .env thay đổi mà không cần build lại.
    /// </summary>
    public static class EnvConfig
    {
        private static readonly object _lock = new object();
        private static Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static DateTime _lastLoadedUtc = DateTime.MinValue;
        private static string _envFilePath;
        private static string _contentRoot;
        private static IConfiguration _configuration;

        public static void Initialize(IConfiguration configuration, string contentRoot)
        {
            _configuration = configuration;
            _contentRoot = contentRoot;
        }

        public static IConfiguration Configuration => _configuration;

        private static string ResolveEnvFilePath()
        {
            if (!string.IsNullOrEmpty(_envFilePath) && File.Exists(_envFilePath))
                return _envFilePath;

            var candidates = new List<string>();
            if (!string.IsNullOrEmpty(_contentRoot))
            {
                candidates.Add(Path.Combine(_contentRoot, ".env"));
                var parent = Directory.GetParent(_contentRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (parent != null) candidates.Add(Path.Combine(parent.FullName, ".env"));
            }
            candidates.Add(Path.Combine(AppContext.BaseDirectory, ".env"));

            foreach (var path in candidates)
            {
                if (File.Exists(path))
                {
                    _envFilePath = path;
                    return path;
                }
            }
            return null;
        }

        private static void EnsureLoaded()
        {
            lock (_lock)
            {
                string path = ResolveEnvFilePath();
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    _values.Clear();
                    _lastLoadedUtc = DateTime.MinValue;
                    return;
                }

                DateTime lastWriteUtc = File.GetLastWriteTimeUtc(path);
                if (lastWriteUtc == _lastLoadedUtc) return;

                var parsed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var rawLine in File.ReadAllLines(path))
                {
                    if (string.IsNullOrWhiteSpace(rawLine)) continue;
                    string line = rawLine.Trim();
                    if (line.StartsWith("#")) continue;

                    int eqIndex = line.IndexOf('=');
                    if (eqIndex <= 0) continue;

                    string key = line.Substring(0, eqIndex).Trim();
                    string val = line.Substring(eqIndex + 1).Trim();

                    if (val.Length >= 2 &&
                        ((val.StartsWith("\"") && val.EndsWith("\"")) ||
                         (val.StartsWith("'") && val.EndsWith("'"))))
                    {
                        val = val.Substring(1, val.Length - 2);
                    }

                    parsed[key] = val;
                }

                _values = parsed;
                _lastLoadedUtc = lastWriteUtc;
            }
        }

        public static string Get(string envKey, string fallbackAppSettingsKey = null)
        {
            EnsureLoaded();

            lock (_lock)
            {
                if (_values.TryGetValue(envKey, out string envFileVal) && !string.IsNullOrWhiteSpace(envFileVal))
                {
                    return envFileVal.Trim();
                }
            }

            string osEnvVal = Environment.GetEnvironmentVariable(envKey);
            if (!string.IsNullOrWhiteSpace(osEnvVal))
            {
                return osEnvVal.Trim();
            }

            string cfgKey = fallbackAppSettingsKey ?? envKey;
            string cfgVal = _configuration?[cfgKey];
            return (cfgVal ?? "").Trim();
        }
    }
}
