using System;
using Microsoft.Data.Sqlite;

namespace LiuYun.Services
{
    /// <summary>
    /// 剪贴板监听配置服务，用于保存和读取监听开关状态
    /// </summary>
    public static class ClipboardMonitorConfigService
    {
        private const string ConfigKey = "ClipboardMonitorEnabled";
        private const bool DefaultEnabled = true;

        /// <summary>
        /// 获取剪贴板监听是否启用
        /// </summary>
        public static bool IsEnabled()
        {
            try
            {
                using var connection = new SqliteConnection(DatabaseService.ConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = "SELECT value FROM config WHERE key = $key";
                command.Parameters.AddWithValue("$key", ConfigKey);

                var result = command.ExecuteScalar();
                if (result == null || result == DBNull.Value)
                {
                    return DefaultEnabled;
                }

                string value = result.ToString() ?? string.Empty;
                return string.Equals(value, "1", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return DefaultEnabled;
            }
        }

        /// <summary>
        /// 设置剪贴板监听是否启用
        /// </summary>
        public static bool SetEnabled(bool enabled)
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
                command.Parameters.AddWithValue("$value", enabled ? "1" : "0");

                command.ExecuteNonQuery();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
