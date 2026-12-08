using Blog.BuildingBlocks.Jobs;
using Blog.BuildingBlocks.Modules;
using Blog.BuildingBlocks.Persistence;
using Blog.Modules.Identity.Application;
using Blog.Modules.Identity.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.Modules.Identity;

public sealed class IdentityModule : IModule
{
    public string Name => "identity";

    public IReadOnlyList<PermissionDefinition> Permissions { get; } =
    [
        new(IdentityPermissions.UsersManage, "查看与管理用户"),
        new(IdentityPermissions.TokensManage, "管理 API Token"),
    ];

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleSchema(configuration, "identity", typeof(IdentityModule).Assembly);
        services.Configure<IdentityOptions>(configuration.GetSection("Identity"));

        services.AddScoped<ISignInService, SignInService>();
        services.AddScoped<IUserQueries, UserQueries>();
        services.AddScoped<IApiTokenService, ApiTokenService>();
        services.AddScoped<IAdminBootstrapper, AdminBootstrapper>();

        services.AddSingleton<IModuleInitializer, AdminRoleInitializer>();
        services.AddScheduledJob<ExpiredSessionCleanupJob>();
    }
}

/// <summary>保证 admin 角色拥有所有模块声明的权限（模块新增权限后自动同步，下线的权限自动移除）。</summary>
internal sealed class AdminRoleInitializer : IModuleInitializer
{
    public int Order => 10;

    public async Task InitializeAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<SqlDatabase>();
        var expected = services.GetRequiredService<IPermissionCatalog>().All.Select(p => p.Name).ToList();

        await using var tx = await db.BeginAsync(ct);
        await tx.ExecuteAsync("""
            INSERT INTO identity.roles (name, description) VALUES (@role, '站长：拥有全部权限')
            ON CONFLICT (name) DO NOTHING
            """, ct, p => p.Add("role", Roles.Admin));
        await tx.ExecuteAsync("DELETE FROM identity.role_permissions WHERE role_name = @role AND NOT (permission = ANY(@expected))", ct,
            p => p.Add("role", Roles.Admin).Add("expected", expected));
        await tx.ExecuteAsync("""
            INSERT INTO identity.role_permissions (role_name, permission)
            SELECT @role, unnest(@expected)
            ON CONFLICT DO NOTHING
            """, ct, p => p.Add("role", Roles.Admin).Add("expected", expected));
        await tx.CommitAsync(ct);
    }
}

internal sealed class ExpiredSessionCleanupJob(TimeProvider clock) : IScheduledJob
{
    public string Name => "identity.expired-session-cleanup";
    public TimeSpan Interval => TimeSpan.FromHours(1);

    public Task RunAsync(IServiceProvider services, CancellationToken ct)
        => services.GetRequiredService<SqlDatabase>()
            .ExecuteAsync("DELETE FROM identity.sessions WHERE expires_at <= @now", ct, p => p.Add("now", clock.GetUtcNow()));
}
