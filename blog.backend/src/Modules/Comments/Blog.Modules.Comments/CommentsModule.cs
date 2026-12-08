using Blog.BuildingBlocks.Modules;
using Blog.BuildingBlocks.Persistence;
using Blog.Modules.Comments.Application;
using Blog.Modules.Comments.Contracts;
using Blog.Modules.Comments.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.Modules.Comments;

public sealed class CommentsModule : IModule
{
    public string Name => "comments";

    public IReadOnlyList<PermissionDefinition> Permissions { get; } =
    [
        new(CommentsPermissions.Moderate, "审核、隐藏、删除评论"),
    ];

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleSchema(configuration, "comments", typeof(CommentsModule).Assembly);
        services.AddScoped<CommentsRepository>();
        services.AddScoped<ICommentsService, CommentsService>();
        services.AddScoped<ICommentsQueries, CommentsQueries>();
    }
}
