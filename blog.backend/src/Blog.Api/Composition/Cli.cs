using Blog.BuildingBlocks.Context;
using Blog.Modules.Identity.Contracts;

namespace Blog.Api.Composition;

/// <summary>
/// 命令行：
///   create-admin --email a@b.com [--username name] [--password ****]   创建或重置管理员（不传密码则交互输入）
///   migrate                                                             只执行数据库迁移与初始化
/// </summary>
public static class Cli
{
    public static bool IsCommand(string[] args) => args.Length > 0 && args[0] is "create-admin" or "migrate";

    public static async Task<int> RunAsync(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args[1..]);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddBlogCore(builder.Configuration);
        builder.Services.AddScoped<IRequestContext>(_ => SystemRequestContext.Instance);
        using var host = builder.Build();

        await host.Services.InitializeModulesAsync();
        if (args[0] == "migrate")
        {
            Console.WriteLine("Database migrated.");
            return 0;
        }

        var options = ParseOptions(args[1..]);
        var email = options.GetValueOrDefault("email") ?? Prompt("Email: ");
        var username = options.GetValueOrDefault("username") ?? string.Empty;
        var password = options.GetValueOrDefault("password") ?? ReadPassword();

        await using var scope = host.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IAdminBootstrapper>().CreateAdminAsync(email, username, password, CancellationToken.None);
        if (!result.IsSuccess)
        {
            Console.Error.WriteLine($"{result.Error!.Code}: {result.Error.Message}");
            return 1;
        }

        Console.WriteLine($"Admin ready: {result.Value.Email} ({result.Value.Username}), roles: {string.Join(", ", result.Value.Roles)}");
        return 0;
    }

    private static Dictionary<string, string> ParseOptions(string[] args)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal))
            {
                map[args[i][2..]] = args[i + 1];
                i++;
            }
        }
        return map;
    }

    private static string Prompt(string label)
    {
        Console.Write(label);
        return Console.ReadLine()?.Trim() ?? string.Empty;
    }

    private static string ReadPassword()
    {
        if (Console.IsInputRedirected) return Console.ReadLine() ?? string.Empty;
        Console.Write("Password: ");
        var chars = new List<char>();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace) { if (chars.Count > 0) chars.RemoveAt(chars.Count - 1); }
            else if (!char.IsControl(key.KeyChar)) chars.Add(key.KeyChar);
        }
        Console.WriteLine();
        return new string(chars.ToArray());
    }
}
