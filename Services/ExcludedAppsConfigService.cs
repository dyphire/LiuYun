using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace LiuYun.Services
{
    /// <summary>
    /// 排除程序配置服务，用于保存和读取排除程序列表
    /// </summary>
    public static class ExcludedAppsConfigService
    {
        private const string ConfigKey = "ExcludedApps";
        private static List<ExcludedAppItem>? _cachedItems;
        private static readonly object _lock = new();

        /// <summary>
        /// 排除程序项
        /// </summary>
        public class ExcludedAppItem
        {
            public string Name { get; set; } = string.Empty;
            public string Pattern { get; set; } = string.Empty;
            private Regex? _compiledRegex;

            public bool IsMatch(string value)
            {
                if (string.IsNullOrWhiteSpace(Pattern))
                {
                    return false;
                }

                try
                {
                    _compiledRegex ??= new Regex(
                        Pattern.Replace("\\", "/").Replace("*", ".*"),
                        RegexOptions.Compiled | RegexOptions.IgnoreCase);
                    return _compiledRegex.IsMatch(value);
                }
                catch
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// 获取排除程序列表
        /// </summary>
        public static List<ExcludedAppItem> GetExcludedApps()
        {
            lock (_lock)
            {
                if (_cachedItems != null)
                {
                    return _cachedItems;
                }

                var items = new List<ExcludedAppItem>();
                try
                {
                    using var connection = new SqliteConnection(DatabaseService.ConnectionString);
                    connection.Open();

                    var command = connection.CreateCommand();
                    command.CommandText = "SELECT value FROM config WHERE key = $key";
                    command.Parameters.AddWithValue("$key", ConfigKey);

                    var result = command.ExecuteScalar();
                    if (result != null && result != DBNull.Value)
                    {
                        string value = result.ToString() ?? string.Empty;
                        if (!string.IsNullOrWhiteSpace(value))
                        {
                            items = DeserializeItems(value);
                        }
                    }
                }
                catch
                {
                    // 忽略错误，返回空列表
                }

                _cachedItems = items;
                return items;
            }
        }

        /// <summary>
        /// 保存排除程序列表
        /// </summary>
        public static bool SaveExcludedApps(List<ExcludedAppItem> items)
        {
            lock (_lock)
            {
                try
                {
                    using var connection = new SqliteConnection(DatabaseService.ConnectionString);
                    connection.Open();

                    var command = connection.CreateCommand();
                    command.CommandText = @"
                        INSERT INTO config (key, value) VALUES ($key, $value)
                        ON CONFLICT(key) DO UPDATE SET value = $value";
                    command.Parameters.AddWithValue("$key", ConfigKey);
                    command.Parameters.AddWithValue("$value", SerializeItems(items));

                    command.ExecuteNonQuery();
                    _cachedItems = items;
                    return true;
                }
                catch
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// 添加排除程序
        /// </summary>
        public static bool AddExcludedApp(string name, string pattern)
        {
            var items = GetExcludedApps().ToList();
            if (items.Any(i => string.Equals(i.Pattern, pattern, StringComparison.OrdinalIgnoreCase)))
            {
                return false; // 已存在
            }

            items.Add(new ExcludedAppItem { Name = name, Pattern = pattern });
            return SaveExcludedApps(items);
        }

        /// <summary>
        /// 删除排除程序
        /// </summary>
        public static bool RemoveExcludedApp(string pattern)
        {
            var items = GetExcludedApps().Where(i => !string.Equals(i.Pattern, pattern, StringComparison.OrdinalIgnoreCase)).ToList();
            return SaveExcludedApps(items);
        }

        /// <summary>
        /// 检查指定进程路径是否被排除
        /// </summary>
        public static bool IsExcluded(string? processPath)
        {
            if (string.IsNullOrWhiteSpace(processPath))
            {
                return false;
            }

            var items = GetExcludedApps();
            return items.Any(item => item.IsMatch(processPath));
        }

        /// <summary>
        /// 清除缓存
        /// </summary>
        public static void ClearCache()
        {
            lock (_lock)
            {
                _cachedItems = null;
            }
        }

        private static string SerializeItems(List<ExcludedAppItem> items)
        {
            var lines = items.Select(i => $"{Escape(i.Name)}|{Escape(i.Pattern)}");
            return string.Join("\n", lines);
        }

        private static List<ExcludedAppItem> DeserializeItems(string value)
        {
            var items = new List<ExcludedAppItem>();
            var lines = value.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var parts = line.Split('|', 2);
                if (parts.Length == 2)
                {
                    items.Add(new ExcludedAppItem
                    {
                        Name = Unescape(parts[0]),
                        Pattern = Unescape(parts[1])
                    });
                }
            }
            return items;
        }

        private static string Escape(string value)
        {
            return value.Replace("\\", "\\\\").Replace("|", "\\|").Replace("\n", "\\n");
        }

        private static string Unescape(string value)
        {
            return value.Replace("\\n", "\n").Replace("\\|", "|").Replace("\\\\", "\\");
        }
    }
}
