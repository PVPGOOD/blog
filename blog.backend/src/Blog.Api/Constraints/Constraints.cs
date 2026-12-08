using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text;
using Blog.BuildingBlocks.Text;

namespace Blog.Api.Constraints;

/// <summary>
/// 标记接口：写接口的请求体必须实现它，管线才会对其执行规范化、校验与审查。
/// 接口上的 <see cref="DynamicallyAccessedMembersAttribute"/> 让 NativeAOT 为所有实现类型保留公开属性的反射元数据。
/// </summary>
[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)]
public interface IRequestBody;

/// <summary>字符串字段已声明的约束类型（用于启动检查：写接口的每个字符串字段都必须声明）。</summary>
public interface IStringFieldDeclaration;

public enum TextFormat { Plain, Markdown }

/// <summary>
/// 用户输入的文本：管线会依次执行 Normalize（Trim、NFC、去控制与零宽字符）→ 长度校验 → 内容审查。
/// 可用于 string 与字符串集合（按元素校验）。
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class UserTextAttribute : ValidationAttribute, IStringFieldDeclaration
{
    public int Max { get; set; } = 1000;
    public int Min { get; set; }
    public bool Required { get; set; }
    public TextFormat Format { get; set; } = TextFormat.Plain;
    public int MaxItems { get; set; } = 50;

    /// <summary>是否送交内容审查（例如 slug 候选值等可关掉）。</summary>
    public bool Moderate { get; set; } = true;

    protected override ValidationResult? IsValid(object? value, ValidationContext context)
    {
        switch (value)
        {
            case null:
                return Required ? Fail(context, "is required") : ValidationResult.Success;
            case string text:
                return CheckText(text, context);
            case IEnumerable<string> items:
                var list = items.ToList();
                if (list.Count > MaxItems) return Fail(context, $"must contain at most {MaxItems} items");
                foreach (var item in list)
                    if (CheckText(item, context) is { } failure && failure != ValidationResult.Success) return failure;
                return ValidationResult.Success;
            default:
                return Fail(context, "must be text");
        }
    }

    private ValidationResult? CheckText(string text, ValidationContext context)
    {
        if (Required && string.IsNullOrWhiteSpace(text)) return Fail(context, "is required");
        if (text.Length < Min) return Fail(context, $"must be at least {Min} characters");
        if (text.Length > Max) return Fail(context, $"must be at most {Max} characters");
        return ValidationResult.Success;
    }

    private static ValidationResult Fail(ValidationContext context, string message)
        => new(message, context.MemberName is null ? null : [context.MemberName]);
}

/// <summary>明确声明「不是面向公众展示的用户文本」（如邮箱、密码、枚举值），跳过审查。</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class NotUserTextAttribute(string reason) : Attribute, IStringFieldDeclaration
{
    public string Reason { get; } = reason;
}

/// <summary>
/// 字符串长度或集合元素个数上限。替代 DataAnnotations 的 MaxLength：后者对任意类型用反射取 Count，NativeAOT 下不可用。
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class MaxSizeAttribute(int max) : ValidationAttribute
{
    public int Max { get; } = max;

    protected override ValidationResult? IsValid(object? value, ValidationContext context)
    {
        var size = value switch
        {
            null => 0,
            string s => s.Length,
            ICollection c => c.Count,
            IEnumerable e => e.Cast<object?>().Count(),
            _ => 0,
        };
        return size <= Max
            ? ValidationResult.Success
            : new ValidationResult(value is string ? $"must be at most {Max} characters" : $"must contain at most {Max} items",
                context.MemberName is null ? null : [context.MemberName]);
    }
}

[AttributeUsage(AttributeTargets.Property)]
public sealed class HttpUrlAttribute : ValidationAttribute, IStringFieldDeclaration
{
    public int Max { get; set; } = 512;

    protected override ValidationResult? IsValid(object? value, ValidationContext context)
        => value is null or "" || (value is string s && s.Length <= Max && SafeUrl.IsHttpUrl(s))
            ? ValidationResult.Success
            : new ValidationResult("must be an http(s) URL", context.MemberName is null ? null : [context.MemberName]);
}

[AttributeUsage(AttributeTargets.Property)]
public sealed class SlugAttribute : ValidationAttribute, IStringFieldDeclaration
{
    protected override ValidationResult? IsValid(object? value, ValidationContext context)
        => value is null or "" || (value is string s && Slugs.IsValid(s))
            ? ValidationResult.Success
            : new ValidationResult("may only contain letters, digits, CJK characters, '-' and '_'", context.MemberName is null ? null : [context.MemberName]);
}

[AttributeUsage(AttributeTargets.Property)]
public sealed class EmailAttribute : ValidationAttribute, IStringFieldDeclaration
{
    protected override ValidationResult? IsValid(object? value, ValidationContext context)
        => value is null or "" || (value is string s && s.Length <= 254 && System.Net.Mail.MailAddress.TryCreate(s, out _))
            ? ValidationResult.Success
            : new ValidationResult("must be a valid email", context.MemberName is null ? null : [context.MemberName]);
}

/// <summary>
/// 请求体类型的反射模型：启动时构建一次并缓存。
/// 支持嵌套：属性类型（或集合元素类型）实现 <see cref="IRequestBody"/> 的，管线会递归规范化、校验与审查；
/// 嵌套对象类型没有实现 <see cref="IRequestBody"/> 的，启动检查直接失败，避免字段绕过管线。
/// </summary>
public sealed class RequestBodyModel
{
    private static readonly ConcurrentDictionary<Type, RequestBodyModel> Cache = new();

    private RequestBodyModel([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type)
    {
        Type = type;
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var validators = property.GetCustomAttributes<ValidationAttribute>(inherit: true).ToArray();
            if (validators.Length > 0) ValidatedProperties.Add((property, validators));

            if (IsStringLike(property.PropertyType))
            {
                var declaration = property.GetCustomAttributes().OfType<IStringFieldDeclaration>().FirstOrDefault();
                StringFields.Add(new StringField(property, declaration as UserTextAttribute, declaration is not null));
            }
            else if (ObjectElementType(property.PropertyType) is { } nested)
            {
                if (typeof(IRequestBody).IsAssignableFrom(nested.Type)) NestedFields.Add(new NestedField(property, nested.Type, nested.IsCollection));
                else UnmarkedObjectFields.Add(property);
            }
        }
    }

    public Type Type { get; }
    public List<StringField> StringFields { get; } = [];
    public List<NestedField> NestedFields { get; } = [];
    public List<PropertyInfo> UnmarkedObjectFields { get; } = [];
    private List<(PropertyInfo Property, ValidationAttribute[] Validators)> ValidatedProperties { get; } = [];

    public IEnumerable<StringField> UserTextFields => StringFields.Where(f => f.UserText is not null);
    public IEnumerable<StringField> UndeclaredFields => StringFields.Where(f => !f.Declared);

    public static RequestBodyModel For([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type)
        => Cache.TryGetValue(type, out var model) ? model : Cache.GetOrAdd(type, new RequestBodyModel(type));

    /// <summary>实现了 <see cref="IRequestBody"/> 的类型（参数类型、嵌套类型）。</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2067",
        Justification = "只接收 IRequestBody 实现类型；接口上的 DynamicallyAccessedMembers 已为其保留公开属性。")]
    public static RequestBodyModel ForBody(Type type)
    {
        if (!typeof(IRequestBody).IsAssignableFrom(type))
            throw new ArgumentException($"{type.Name} does not implement IRequestBody.", nameof(type));
        return For(type);
    }

    /// <summary>
    /// 按属性上的 <see cref="ValidationAttribute"/> 校验（不含嵌套对象，嵌套由 <see cref="Visit"/> 逐层调用）。
    /// 返回 (JSON 字段名, 错误信息)。不使用 Validator.TryValidateObject：它依赖无法静态分析的反射。
    /// </summary>
    public IEnumerable<(string Member, string Message)> Validate(object instance)
    {
        foreach (var (property, validators) in ValidatedProperties)
        {
            var value = property.GetValue(instance);
            var context = new ValidationContext(instance, property.Name, null, null) { MemberName = property.Name };
            foreach (var validator in validators)
            {
                if (validator.GetValidationResult(value, context) is { } failure && failure != ValidationResult.Success)
                    yield return (char.ToLowerInvariant(property.Name[0]) + property.Name[1..], failure.ErrorMessage ?? "is invalid");
            }
        }
    }

    /// <summary>本类型及所有嵌套类型的约束缺失项（启动检查使用）。</summary>
    public IEnumerable<string> DeclarationIssues() => Issues([]);

    /// <summary>本类型及嵌套类型中是否有需要送审的文本字段。</summary>
    public bool HasModeratedText() => Moderated([]);

    /// <summary>遍历请求体实例及其嵌套对象；path 为 JSON 路径前缀（如 <c>socialLinks[0].</c>），顶层为空串。</summary>
    public static void Visit(object body, RequestBodyModel model, Action<object, RequestBodyModel, string> visitor, string path = "")
    {
        visitor(body, model, path);
        foreach (var nested in model.NestedFields)
        {
            var name = path + nested.JsonName;
            var value = nested.Property.GetValue(body);
            if (value is null) continue;
            if (!nested.IsCollection)
            {
                Visit(value, nested.Model, visitor, name + ".");
                continue;
            }
            var index = 0;
            foreach (var item in (IEnumerable)value)
            {
                if (item is not null) Visit(item, nested.Model, visitor, $"{name}[{index}].");
                index++;
            }
        }
    }

    private IEnumerable<string> Issues(HashSet<Type> visited)
    {
        if (!visited.Add(Type)) yield break;
        foreach (var field in UndeclaredFields)
            yield return $"{Type.Name}.{field.Property.Name} 是字符串字段，必须标注 [UserText] 或 [NotUserText] 等约束";
        foreach (var property in UnmarkedObjectFields)
            yield return $"{Type.Name}.{property.Name} 是嵌套对象，其类型必须实现 IRequestBody，才能被管线规范化、校验与审查";
        foreach (var nested in NestedFields)
            foreach (var issue in nested.Model.Issues(visited))
                yield return issue;
    }

    private bool Moderated(HashSet<Type> visited)
        => visited.Add(Type) && (UserTextFields.Any(f => f.UserText!.Moderate) || NestedFields.Any(n => n.Model.Moderated(visited)));

    public sealed record StringField(PropertyInfo Property, UserTextAttribute? UserText, bool Declared)
    {
        public string JsonName => char.ToLowerInvariant(Property.Name[0]) + Property.Name[1..];
    }

    public sealed record NestedField(PropertyInfo Property, Type ElementType, bool IsCollection)
    {
        public string JsonName => char.ToLowerInvariant(Property.Name[0]) + Property.Name[1..];
        public RequestBodyModel Model => ForBody(ElementType);
    }

    private static bool IsStringLike(Type type)
        => type == typeof(string) || (type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type)
                                     && type.IsGenericType && type.GetGenericArguments() is [var arg] && arg == typeof(string));

    /// <summary>自定义对象类型或其集合（排除字符串、值类型与框架类型）。</summary>
    private static (Type Type, bool IsCollection)? ObjectElementType(Type type)
    {
        if (IsCustomClass(type)) return (type, false);
        if (type.IsGenericType && typeof(IEnumerable).IsAssignableFrom(type) && type.GetGenericArguments() is [var arg] && IsCustomClass(arg))
            return (arg, true);
        if (type.IsArray && type.GetElementType() is { } element && IsCustomClass(element)) return (element, true);
        return null;
    }

    private static bool IsCustomClass(Type type)
        => type.IsClass && type != typeof(string) && !typeof(Delegate).IsAssignableFrom(type)
           && type.Namespace?.StartsWith("System", StringComparison.Ordinal) != true
           && type.Namespace?.StartsWith("Microsoft", StringComparison.Ordinal) != true;
}

public static class TextNormalizer
{
    /// <summary>
    /// 存储前的规范化：Trim、Unicode NFC、去除除换行与制表符之外的控制字符和零宽字符，统一换行符。
    /// 不用 NFKC：它会把中文全角标点（，：；？！（））折叠成半角，改变用户原文。
    /// 防「全角字母 / 兼容字符」绕过审查的折叠只在审查匹配时做（见 <see cref="ForMatching"/>）。
    /// </summary>
    public static string Normalize(string value)
    {
        var normalized = value.Replace("\r\n", "\n").Replace('\r', '\n').Normalize(NormalizationForm.FormC);
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            if (char.IsControl(c) && c is not '\n' and not '\t') continue;
            if (c is '\u200B' or '\u200C' or '\u200D' or '\u2060' or '\uFEFF') continue;
            sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    /// <summary>仅用于匹配（审查词库等）：NFKC 折叠全角 / 兼容字符并转小写，结果不回写。</summary>
    public static string ForMatching(string value) => value.Normalize(NormalizationForm.FormKC).ToLowerInvariant();

    public static void NormalizeInPlace(object body, RequestBodyModel model)
    {
        foreach (var field in model.UserTextFields)
        {
            var property = field.Property;
            if (!property.CanWrite) continue;
            switch (property.GetValue(body))
            {
                case string text:
                    property.SetValue(body, Normalize(text));
                    break;
                case IEnumerable<string> items when property.PropertyType.IsAssignableFrom(typeof(List<string>)):
                    property.SetValue(body, items.Select(Normalize).Where(s => s.Length > 0).ToList());
                    break;
            }
        }
    }
}
