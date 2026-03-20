using Newtonsoft.Json;
using System.IO;

namespace AppDataMigrator
{
    public class Config
    {
        public string TargetBasePath { get; set; } = "D:\\AppDataMigration";
        public int ThreadCount { get; set; } = Environment.ProcessorCount * 2;
        public int BufferSizeKB { get; set; } = 128;
        public string ChecksumAlgorithm { get; set; } = "SHA256";
        public string LogPath { get; set; } = "D:\\MigrationLogs";
        public bool BackupEnabled { get; set; } = true;
        public bool CreateSymlinks { get; set; } = true;
    }

    public static class ConfigManager
    {
        public static Config LoadConfig(string configPath)
        {
            if (!File.Exists(configPath))
            {
                // 创建默认配置
                var defaultConfig = new Config();
                SaveConfig(configPath, defaultConfig);
                return defaultConfig;
            }

            var json = File.ReadAllText(configPath);
            return JsonConvert.DeserializeObject<Config>(json);
        }

        public static void SaveConfig(string configPath, Config config)
        {
            var json = JsonConvert.SerializeObject(config, Formatting.Indented);
            File.WriteAllText(configPath, json);
        }
    }
}