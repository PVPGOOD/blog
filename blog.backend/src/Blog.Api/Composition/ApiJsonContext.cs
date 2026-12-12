using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Blog.Api.Endpoints;
using Blog.Api.Errors;
using Blog.BuildingBlocks.Modules;
using Blog.BuildingBlocks.Paging;
using Blog.Modules.Analytics.Contracts;
using Blog.Modules.Audit.Contracts;
using Blog.Modules.Comments.Contracts;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Identity.Contracts;
using Blog.Modules.Links.Contracts;
using Blog.Modules.Media.Contracts;
using Blog.Modules.Site.Contracts;

namespace Blog.Api.Composition;

/// <summary>
/// 接口 JSON 的源生成元数据（NativeAOT 下禁用了反射序列化）。
///
/// 新增接口时：请求体与响应类型都要在这里登记，否则运行时报 NotSupportedException。
/// 列表响应登记实际的声明类型（如 <c>IReadOnlyList&lt;T&gt;</c>、<c>Paged&lt;T&gt;</c>）。
/// 服务端 JSON 只使用本上下文（JIT 下也一样），漏登记会被 ApiSurfaceTests 暴露。
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
// ── 路由 / 查询参数的基础类型（OpenAPI 文档生成时需要其 JSON Schema）──
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(bool?))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(int?))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(long?))]
[JsonSerializable(typeof(Guid))]
[JsonSerializable(typeof(Guid?))]
[JsonSerializable(typeof(DateTimeOffset))]
[JsonSerializable(typeof(DateTimeOffset?))]
// ── 平台与错误 ──
[JsonSerializable(typeof(ApiProblem))]
[JsonSerializable(typeof(HealthResponse))]
[JsonSerializable(typeof(VersionResponse))]
[JsonSerializable(typeof(CrawlerReport))]
[JsonSerializable(typeof(ReadyResponse))]
[JsonSerializable(typeof(ReadyCheck))]
[JsonSerializable(typeof(IReadOnlyList<ReadyCheck>))]
[JsonSerializable(typeof(SetupAdminBody))]
[JsonSerializable(typeof(HumanCheckConfig))]
[JsonSerializable(typeof(JsonObject))]
// ── Identity ──
[JsonSerializable(typeof(LoginBody))]
[JsonSerializable(typeof(CreateTokenBody))]
[JsonSerializable(typeof(MeResponse))]
[JsonSerializable(typeof(AuthProviderView[]))]
[JsonSerializable(typeof(IReadOnlyList<PermissionDefinition>))]
[JsonSerializable(typeof(IReadOnlyList<UserProfile>))]
[JsonSerializable(typeof(IReadOnlyList<ApiTokenSummary>))]
[JsonSerializable(typeof(ApiTokenSummary))]
[JsonSerializable(typeof(CreatedApiToken))]
// ── Content ──
[JsonSerializable(typeof(PageBody))]
[JsonSerializable(typeof(LockPostBody))]
[JsonSerializable(typeof(ConnectRepositoryBody))]
[JsonSerializable(typeof(ReplaceTokenBody))]
[JsonSerializable(typeof(RepairWebhookBody))]
[JsonSerializable(typeof(Paged<PostListItem>))]
[JsonSerializable(typeof(PostDetail))]
[JsonSerializable(typeof(IReadOnlyList<ArchiveEntry>))]
[JsonSerializable(typeof(IReadOnlyList<TaxonomyCount>))]
[JsonSerializable(typeof(PageView))]
[JsonSerializable(typeof(IReadOnlyList<PageView>))]
[JsonSerializable(typeof(Paged<AdminPostSummary>))]
[JsonSerializable(typeof(AdminPostDetail))]
[JsonSerializable(typeof(AdminPostSummary))]
[JsonSerializable(typeof(ArticleDraftBody))]
[JsonSerializable(typeof(ArticleDraftBranchBody))]
[JsonSerializable(typeof(ArticleDraft))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(IReadOnlyList<ArticleDraftCommit>))]
[JsonSerializable(typeof(ArticleDraftDiff))]
[JsonSerializable(typeof(ArticlePreview))]
[JsonSerializable(typeof(ArticlePublish))]
[JsonSerializable(typeof(ArticleImageLink))]
[JsonSerializable(typeof(IReadOnlyList<CategoryStat>))]
[JsonSerializable(typeof(AffectedResponse))]
[JsonSerializable(typeof(ContentRepositoryView))]
[JsonSerializable(typeof(ConnectRepositoryResult))]
[JsonSerializable(typeof(TemplateUpdateResult))]
[JsonSerializable(typeof(SyncRunView))]
[JsonSerializable(typeof(IReadOnlyList<SyncRunView>))]
// ── Comments / Links ──
[JsonSerializable(typeof(CreateCommentBody))]
[JsonSerializable(typeof(VoteBody))]
[JsonSerializable(typeof(AnonIdentityBody))]
[JsonSerializable(typeof(AnonIdentityResponse))]
[JsonSerializable(typeof(CommentThread))]
[JsonSerializable(typeof(CommentView))]
[JsonSerializable(typeof(VoteResult))]
[JsonSerializable(typeof(AdminCommentView))]
[JsonSerializable(typeof(Paged<AdminCommentView>))]
[JsonSerializable(typeof(ApplyLinkBody))]
[JsonSerializable(typeof(LinkBody))]
[JsonSerializable(typeof(LinkGroupBody))]
[JsonSerializable(typeof(LinkSettingsBody))]
[JsonSerializable(typeof(LinkSettings))]
[JsonSerializable(typeof(PublicLinksDirectory))]
[JsonSerializable(typeof(LinkApplicationAccepted))]
[JsonSerializable(typeof(AdminLink))]
[JsonSerializable(typeof(IReadOnlyList<AdminLink>))]
[JsonSerializable(typeof(LinkGroupView))]
[JsonSerializable(typeof(IReadOnlyList<LinkGroupView>))]
// ── Media / Analytics / Audit ──
[JsonSerializable(typeof(SignUploadBody))]
[JsonSerializable(typeof(SignedUpload))]
[JsonSerializable(typeof(MediaItem))]
[JsonSerializable(typeof(Paged<MediaItem>))]
[JsonSerializable(typeof(TrackBody))]
[JsonSerializable(typeof(TrackResult))]
[JsonSerializable(typeof(AnalyticsOverview))]
[JsonSerializable(typeof(AnalyticsIpPage))]
[JsonSerializable(typeof(IReadOnlyList<TimelinePoint>))]
[JsonSerializable(typeof(IReadOnlyList<TopPost>))]
[JsonSerializable(typeof(IReadOnlyList<SourceStat>))]
[JsonSerializable(typeof(IReadOnlyList<CountByKey>))]
[JsonSerializable(typeof(Paged<AuditRecord>))]
// ── Site / SEO ──
[JsonSerializable(typeof(SiteSettingsBody))]
[JsonSerializable(typeof(SiteProfileBody))]
[JsonSerializable(typeof(IndexNowBody))]
[JsonSerializable(typeof(SiteInfo))]
[JsonSerializable(typeof(SiteSettingsView))]
[JsonSerializable(typeof(SiteProfileView))]
[JsonSerializable(typeof(SiteOverview))]
[JsonSerializable(typeof(SeoDocument))]
[JsonSerializable(typeof(SeoDiagnosticsReport))]
[JsonSerializable(typeof(IndexNowSubmission))]
[JsonSerializable(typeof(IndexNowStatus))]
internal sealed partial class ApiJsonContext : JsonSerializerContext;

/// <summary>
/// 枚举统一以 camelCase 字符串收发（与前端约定一致）。
/// 使用泛型转换器：非泛型 JsonStringEnumConverter 需要运行时生成代码。
/// </summary>
internal static class ApiJsonEnums
{
    public static void AddConverters(IList<JsonConverter> converters)
    {
        Add<PostStatus>();
        Add<SyncTrigger>();
        Add<SyncOutcome>();
        Add<PublicPostKind>();
        Add<CommentStatus>();
        Add<CommentModerationAction>();
        Add<VoteValue>();
        Add<LinkStatus>();
        Add<LinkAction>();
        Add<MediaStatus>();
        Add<AuditSource>();
        Add<SeoResolutionKind>();

        void Add<TEnum>() where TEnum : struct, Enum
        {
            if (!converters.OfType<JsonStringEnumConverter<TEnum>>().Any())
                converters.Add(new JsonStringEnumConverter<TEnum>(JsonNamingPolicy.CamelCase));
        }
    }
}
