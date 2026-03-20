using System;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Diagnostics;
using Spectre.Console;
using Serilog;

namespace AppDataMigrator
{
    public class MigrationEngine
    {
        private Config config;
        private StateManager stateManager;
        private List<string> appDataPaths;
        private long totalFiles = 0;
        private long processedFiles = 0;
        private long totalSize = 0;
        private long processedSize = 0;
        private Stopwatch stopwatch = new Stopwatch();

        public MigrationEngine(Config config, StateManager stateManager)
        {
            this.config = config;
            this.stateManager = stateManager;
            InitializeAppDataPaths();
        }

        private void InitializeAppDataPaths()
        {
            appDataPaths = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), // Roaming
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), // Local
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow") // LocalLow
            };
        }

        public async Task Run()
        {
            // 创建目标目录
            foreach (var sourcePath in appDataPaths)
            {
                var targetPath = GetTargetPath(sourcePath);
                Directory.CreateDirectory(targetPath);
            }

            // 备份（如果启用）
            if (config.BackupEnabled)
            {
                await CreateBackup();
            }

            // 扫描文件
            var fileList = await ScanFiles();
            totalFiles = fileList.Count;

            // 计算总大小
            totalSize = fileList.Sum(f => new FileInfo(f).Length);

            // 显示进度
            stopwatch.Start();
            await MigrateFiles(fileList);
            stopwatch.Stop();

            // 创建符号链接（如果启用）
            if (config.CreateSymlinks)
            {
                CreateSymlinks();
            }

            // 显示统计信息
            DisplayStatistics();
        }

        private string GetTargetPath(string sourcePath)
        {
            var appDataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData");
            var relativePath = sourcePath.Substring(appDataRoot.Length);
            return Path.Combine(config.TargetBasePath, relativePath.TrimStart('\\'));
        }

        private async Task CreateBackup()
        {
            var backupPath = Path.Combine(config.TargetBasePath, "Backup", DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            Directory.CreateDirectory(backupPath);

            foreach (var sourcePath in appDataPaths)
            {
                var targetPath = Path.Combine(backupPath, Path.GetFileName(sourcePath));
                await CopyDirectory(sourcePath, targetPath);
            }

            Log.Information("备份完成: {BackupPath}", backupPath);
        }

        private async Task<List<string>> ScanFiles()
        {
            var fileList = new List<string>();

            foreach (var path in appDataPaths)
            {
                if (Directory.Exists(path))
                {
                    var files = Directory.GetFiles(path, "*", SearchOption.AllDirectories);
                    fileList.AddRange(files);
                }
            }

            return fileList;
        }

        private async Task MigrateFiles(List<string> fileList)
        {
            var options = new ParallelOptions { MaxDegreeOfParallelism = config.ThreadCount };

            await AnsiConsole.Progress().StartAsync(async ctx =>
            {
                var task = ctx.AddTask("迁移文件", maxValue: totalFiles);

                await Task.Run(() =>
                {
                    Parallel.ForEach(fileList, options, file =>
                    {
                        MigrateSingleFile(file);
                        Interlocked.Increment(ref processedFiles);
                        task.Value = processedFiles;
                    });
                });
            });
        }

        private void MigrateSingleFile(string sourcePath)
        {
            try
            {
                var targetPath = GetTargetPath(sourcePath);
                var targetDir = Path.GetDirectoryName(targetPath);

                if (!Directory.Exists(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                }

                // 检查是否需要迁移
                if (!NeedMigrate(sourcePath, targetPath))
                {
                    Log.Information("跳过文件: {SourcePath}", sourcePath);
                    return;
                }

                // 复制文件
                using var srcStream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: config.BufferSizeKB * 1024);
                using var tgtStream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: config.BufferSizeKB * 1024);
                srcStream.CopyTo(tgtStream);

                // 复制权限
                var srcAcl = File.GetAccessControl(sourcePath);
                File.SetAccessControl(targetPath, srcAcl);

                // 计算校验和
                var checksum = ComputeChecksum(sourcePath);

                // 保存状态
                var state = new MigrationState
                {
                    SourcePath = sourcePath,
                    TargetPath = targetPath,
                    LastModified = File.GetLastWriteTimeUtc(sourcePath),
                    FileSize = new FileInfo(sourcePath).Length,
                    Checksum = checksum,
                    Status = 1,
                    RetryCount = 0
                };
                stateManager.SaveState(state);

                Interlocked.Add(ref processedSize, state.FileSize);
                Log.Information("迁移成功: {SourcePath} -> {TargetPath}", sourcePath, targetPath);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "迁移失败: {SourcePath}", sourcePath);
                var state = stateManager.GetState(sourcePath) ?? new MigrationState { SourcePath = sourcePath, RetryCount = 0 };
                state.Status = 2;
                state.RetryCount++;
                stateManager.SaveState(state);
            }
        }

        private bool NeedMigrate(string source, string target)
        {
            if (!File.Exists(target)) return true;

            var srcInfo = new FileInfo(source);
            var tgtInfo = new FileInfo(target);

            return srcInfo.LastWriteTimeUtc > tgtInfo.LastWriteTimeUtc ||
                   srcInfo.Length != tgtInfo.Length ||
                   ComputeChecksum(source) != ComputeChecksum(target);
        }

        private string ComputeChecksum(string filePath)
        {
            using var sha256 = SHA256.Create();
            using var stream = File.OpenRead(filePath);
            byte[] hashBytes = sha256.ComputeHash(stream);
            return BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant();
        }

        private void CreateSymlinks()
        {
            foreach (var sourcePath in appDataPaths)
            {
                var targetPath = GetTargetPath(sourcePath);
                
                // 备份原目录
                var backupPath = sourcePath + "_backup";
                if (Directory.Exists(sourcePath))
                {
                    Directory.Move(sourcePath, backupPath);
                }

                // 创建符号链接
                try
                {
                    var junctionCmd = $"mklink /J \"{sourcePath}\" \"{targetPath}\"";
                    var process = new Process
                    {
                        StartInfo = new ProcessStartInfo("cmd.exe", $"/c {junctionCmd}")
                        {
                            Verb = "runas",
                            CreateNoWindow = true,
                            UseShellExecute = true
                        }
                    };
                    process.Start();
                    process.WaitForExit();

                    if (process.ExitCode == 0)
                    {
                        Log.Information("创建符号链接成功: {SourcePath} -> {TargetPath}", sourcePath, targetPath);
                        // 删除备份
                        Directory.Delete(backupPath, true);
                    }
                    else
                    {
                        Log.Error("创建符号链接失败，恢复原目录: {SourcePath}", sourcePath);
                        Directory.Move(backupPath, sourcePath);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "创建符号链接异常，恢复原目录: {SourcePath}", sourcePath);
                    if (Directory.Exists(backupPath))
                    {
                        Directory.Move(backupPath, sourcePath);
                    }
                }
            }
        }

        private void DisplayStatistics()
        {
            var elapsed = stopwatch.Elapsed;
            var speed = processedSize / elapsed.TotalSeconds / (1024 * 1024); // MB/s

            AnsiConsole.MarkupLine("[green]=== 迁移统计 ===[/]");
            AnsiConsole.MarkupLine($"[blue]总文件数:[/] {totalFiles}");
            AnsiConsole.MarkupLine($"[blue]已处理:[/] {processedFiles}");
            AnsiConsole.MarkupLine($"[blue]总大小:[/] {FormatSize(totalSize)}");
            AnsiConsole.MarkupLine($"[blue]已迁移:[/] {FormatSize(processedSize)}");
            AnsiConsole.MarkupLine($"[blue]耗时:[/] {elapsed.Hours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}");
            AnsiConsole.MarkupLine($"[blue]速度:[/] {speed:F2} MB/s");
        }

        private string FormatSize(long bytes)
        {
            if (bytes >= 1024 * 1024 * 1024)
                return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
            if (bytes >= 1024 * 1024)
                return $"{bytes / (1024.0 * 1024.0):F2} MB";
            if (bytes >= 1024)
                return $"{bytes / 1024.0:F2} KB";
            return $"{bytes} B";
        }

        private async Task CopyDirectory(string sourceDir, string targetDir)
        {
            Directory.CreateDirectory(targetDir);

            foreach (var file in Directory.GetFiles(sourceDir))
            {
                var targetFile = Path.Combine(targetDir, Path.GetFileName(file));
                File.Copy(file, targetFile, true);
            }

            foreach (var subDir in Directory.GetDirectories(sourceDir))
            {
                var targetSubDir = Path.Combine(targetDir, Path.GetFileName(subDir));
                await CopyDirectory(subDir, targetSubDir);
            }
        }
    }
}