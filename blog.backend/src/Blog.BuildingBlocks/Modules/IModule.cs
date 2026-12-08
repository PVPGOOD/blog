using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.BuildingBlocks.Modules;

public sealed record PermissionDefinition(string Name, string Description);

/// <summary>模块注册入口。Blog.Api 对模块实现项目只允许调用这个接口。</summary>
public interface IModule
{
    string Name { get; }
    IReadOnlyList<PermissionDefinition> Permissions { get; }
    void Register(IServiceCollection services, IConfiguration configuration);
}

/// <summary>启动时按 Order 执行：迁移数据库、写入种子数据等。</summary>
public interface IModuleInitializer
{
    int Order { get; }
    Task InitializeAsync(IServiceProvider services, CancellationToken ct);
}

/// <summary>所有模块声明的权限汇总，由 Identity 用于给 admin 角色授予全部权限。</summary>
public interface IPermissionCatalog
{
    IReadOnlyList<PermissionDefinition> All { get; }
    bool Exists(string permission);
}

public sealed class PermissionCatalog(IEnumerable<IModule> modules) : IPermissionCatalog
{
    public IReadOnlyList<PermissionDefinition> All { get; } =
        modules.SelectMany(m => m.Permissions).DistinctBy(p => p.Name).OrderBy(p => p.Name).ToList();

    public bool Exists(string permission) => All.Any(p => p.Name == permission);
}
