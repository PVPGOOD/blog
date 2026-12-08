using System.Reflection;
using Blog.Api.Composition;
using Blog.BuildingBlocks.Modules;

namespace Blog.ArchitectureTests;

/// <summary>
/// 模块边界规则（docs/architecture.md 第 3 节）。违反任何一条都会让 CI 失败。
/// </summary>
public class DependencyRulesTests
{
    private static readonly Assembly[] ModuleAssemblies = BlogModules.All.Select(m => m.GetType().Assembly).Distinct().ToArray();

    private static readonly Assembly[] ContractAssemblies = ModuleAssemblies
        .Select(a => Assembly.Load(a.GetName().Name + ".Contracts"))
        .ToArray();

    private static readonly Assembly BuildingBlocks = typeof(IModule).Assembly;

    private static IEnumerable<string> References(Assembly assembly)
        => assembly.GetReferencedAssemblies().Select(r => r.Name!).Where(n => n.StartsWith("Blog.", StringComparison.Ordinal));

    public static TheoryData<string> Modules => new(ModuleAssemblies.Select(a => a.GetName().Name!));
    public static TheoryData<string> Contracts => new(ContractAssemblies.Select(a => a.GetName().Name!));

    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_references_only_building_blocks_its_contracts_and_other_contracts(string moduleName)
    {
        var assembly = Assembly.Load(moduleName);
        var violations = References(assembly)
            .Where(r => r != BuildingBlocks.GetName().Name && !r.EndsWith(".Contracts", StringComparison.Ordinal))
            .ToList();
        Assert.True(violations.Count == 0, $"{moduleName} 引用了其他模块的实现：{string.Join(", ", violations)}");
    }

    [Theory]
    [MemberData(nameof(Contracts))]
    public void Contracts_reference_only_building_blocks(string contractsName)
    {
        var violations = References(Assembly.Load(contractsName)).Where(r => r != BuildingBlocks.GetName().Name).ToList();
        Assert.True(violations.Count == 0, $"{contractsName} 只能引用 BuildingBlocks，实际引用：{string.Join(", ", violations)}");
    }

    [Fact]
    public void Building_blocks_reference_no_module_and_no_aspnetcore()
    {
        var references = BuildingBlocks.GetReferencedAssemblies().Select(r => r.Name!).ToList();
        Assert.DoesNotContain(references, r => r.StartsWith("Blog.", StringComparison.Ordinal));
        Assert.DoesNotContain(references, r => r.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Modules))]
    [MemberData(nameof(Contracts))]
    public void Modules_do_not_depend_on_aspnetcore(string assemblyName)
    {
        var aspNet = Assembly.Load(assemblyName).GetReferencedAssemblies().Select(r => r.Name!)
            .Where(r => r.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)).ToList();
        Assert.True(aspNet.Count == 0, $"{assemblyName} 不应引用 ASP.NET Core：{string.Join(", ", aspNet)}");
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_exposes_only_its_registration_entry(string moduleName)
    {
        var publicTypes = Assembly.Load(moduleName).GetExportedTypes()
            .Where(t => !t.Namespace!.Contains(".Migrations", StringComparison.Ordinal))
            .ToList();
        Assert.True(publicTypes.Count == 1 && typeof(IModule).IsAssignableFrom(publicTypes[0]),
            $"{moduleName} 除 XxxModule 外不应有 public 类型：{string.Join(", ", publicTypes.Select(t => t.Name))}");
    }

    [Fact]
    public void Api_uses_module_implementations_only_through_imodule()
    {
        var api = typeof(BlogModules).Assembly;
        var moduleNames = ModuleAssemblies.Select(a => a.GetName().Name).ToHashSet();
        var offending = api.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType))
                .Select(type => (Owner: t, Type: type)))
            .Where(x => moduleNames.Contains(x.Type.Assembly.GetName().Name) && !typeof(IModule).IsAssignableFrom(x.Type))
            .Select(x => $"{x.Owner.Name} → {x.Type.FullName}")
            .Distinct()
            .ToList();
        Assert.True(offending.Count == 0, "Blog.Api 只能通过 Contracts 使用模块：" + string.Join("; ", offending));
    }
}
