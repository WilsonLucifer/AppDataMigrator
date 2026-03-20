using System;
using System.IO;
using System.Threading.Tasks;
using Serilog;
using Spectre.Console;

namespace AppDataMigrator
{
    class Program
    {
        static async Task Main(string[] args)
        {
            // 初始化日志
            Log.Logger = new LoggerConfiguration()
                .ReadFrom.Json("serilog.json")
                .CreateLogger();

            try
            {
                Log.Information("AppData迁移程序启动");

                // 加载配置
                var config = ConfigManager.LoadConfig("config.json");

                // 初始化状态管理器
                var stateManager = new StateManager(config);

                // 初始化迁移引擎
                var migrator = new MigrationEngine(config, stateManager);

                // 执行迁移
                await migrator.Run();

                Log.Information("AppData迁移完成");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "迁移过程中发生错误");
                AnsiConsole.MarkupLine("[red]迁移过程中发生错误，请查看日志获取详细信息[/]");
            }
            finally
            {
                Log.CloseAndFlush();
            }

            AnsiConsole.MarkupLine("[green]按任意键退出...[/]");
            Console.ReadKey();
        }
    }
}