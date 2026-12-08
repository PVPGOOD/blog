using System.Reflection;
using System.Runtime.InteropServices;

namespace Blog.Api.Composition;

/// <summary>
/// 当前进程的构建信息。镜像构建时由 ci/package.sh 写入环境变量：
///
///   APP_VERSION  semver tag 去掉 v（非 tag 构建为短 SHA）
///   GIT_COMMIT   完整 commit
///   BUILD_TIME   UTC ISO-8601
///
/// 本地运行没有这些变量：版本为 dev，commit 取程序集 InformationalVersion 里 + 之后的部分（有的话）。
/// 前端按 <see cref="Version"/> 判断是否在自己接受的后端 tag 范围内。
/// </summary>
public static class BuildInfo
{
    public const string Name = "blog-api";

    public static string Version { get; } = Env("APP_VERSION") ?? "dev";

    public static string? Commit { get; } = Env("GIT_COMMIT") ?? AssemblyCommit();

    public static string? ShortCommit { get; } = Commit is { Length: > 8 } c ? c[..8] : Commit;

    public static DateTimeOffset? BuildTime { get; } =
        DateTimeOffset.TryParse(Env("BUILD_TIME"), out var t) ? t.ToUniversalTime() : null;

    public static DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;

    /// <summary>native-aot 或 jit（本地 dotnet run / 测试）。</summary>
    /// <remarks>
    /// 用发布时定义的编译常量 NATIVE_AOT（见 Blog.Api.csproj）。RuntimeFeature.IsDynamicCodeSupported 在
    /// PublishAot 项目的 JIT 运行下也是 false；Assembly.Location 会被 ILC 报 IL3000（警告即错误，#pragma 压不住）。
    /// </remarks>
    public static string Runtime { get; } =
#if NATIVE_AOT
        "native-aot · " + RuntimeInformation.FrameworkDescription;
#else
        "jit · " + RuntimeInformation.FrameworkDescription;
#endif

    /// <summary>响应头 X-Api-Version 的值，例如 0.1.0+3bdc4546。</summary>
    public static string HeaderValue { get; } = ShortCommit is null || Version == ShortCommit ? Version : $"{Version}+{ShortCommit}";

    public const string HeaderName = "X-Api-Version";

    private static string? Env(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v.Trim() : null;

    private static string? AssemblyCommit()
    {
        var info = typeof(BuildInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var plus = info?.IndexOf('+') ?? -1;
        return plus >= 0 && plus < info!.Length - 1 ? info[(plus + 1)..] : null;
    }
}
