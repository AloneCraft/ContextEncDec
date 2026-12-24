using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ContextEncDec.Hosts.Tests;

/// <summary>
/// 公開する型とメンバーが、仕様書 9 章のコードと一致すること。9 章のコードを構文として読み、実物(リフレクション)と、1 行ずつ同じ形の文にして比べる。
/// </summary>
public class ApiTests
{
    /// <summary>9 章には書いていないが、公開しているもの。理由のないものは足さない。</summary>
    private static readonly Dictionary<string, string> s_explained = new()
    {
        ["KeyNumbersExtensions: public static TKey? CodeOrNull<TKey, TC>(this ReferenceModel<TKey> reference, ref TC c, TKey? key, int context = 0) where TKey : struct where TC : struct, IContextCoder, allows ref struct"]
            = "9 章の「値型のキーには、同じ名前の拡張メソッドを用意する」",
        ["ContextPackAttribute<T, TModel>: public ContextPackAttribute()"] = "属性として付けるために要る。書かなくても付くので、9 章では省いてある",
    };

    [Fact]
    public void 仕様書の9章と一致する()
    {
        var specified = Specified().ToHashSet();
        var actual = Actual().ToHashSet();
        Assert.True(specified.Count > 100, "9 章を読めていない");
        Assert.Equal([], specified.Except(actual).Order(StringComparer.Ordinal));
        Assert.Equal(s_explained.Keys.Order(StringComparer.Ordinal), actual.Except(specified).Order(StringComparer.Ordinal));
    }

    // ---- 仕様書の側 ----

    private static IEnumerable<string> Specified()
    {
        string text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Specification.md"));
        text = text[text.IndexOf("\n## 9. ", StringComparison.Ordinal)..];
        string code = Regex.Match(text, "```csharp\\r?\\n(.*?)```", RegexOptions.Singleline).Groups[1].Value;
        // 節の見出しのコメントに書いてある、整形器の型制約を、ふつうの書き方に直す。
        code = Regex.Replace(code, @"(struct (?:MemoryPack|Apex)ContextFormatter<T, TModel>[^;]*|class ContextPackAttribute<T, TModel>[^;]*);", "$1 where TModel : ContextModel<T>, new();");
        // この 3 つは、作る側のメソッド(KeepMap、Keys、Reference)にだけ notnull が書いてある。型にも同じ制約がないと、ビルドできない。
        code = Regex.Replace(code, @"class (KeptMap<TKey, TValue>|KeyNumbers<TKey> : IKeyNumbers<TKey>|ReferenceModel<TKey>)", "class $1 where TKey : notnull");
        var root = CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.Latest)).GetCompilationUnitRoot();
        foreach (var type in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
        {
            string name = type.Identifier.Text + ((type as TypeDeclarationSyntax)?.TypeParameterList is { } p ? Generic(p) : "");
            string modifiers = Words(type.Modifiers.Select(m => m.Text));
            string kind = type switch { EnumDeclarationSyntax => "enum", ClassDeclarationSyntax => "class", InterfaceDeclarationSyntax => "interface", _ => "struct" };
            var bases = type.BaseList?.Types.Select(b => b.Type.ToString()) ?? [];
            // 引数つきの基底型の呼出しは、型だけを比べる。
            yield return $"{Words([modifiers, kind])} {name}{(bases.Any() ? " : " + string.Join(", ", bases.Order(StringComparer.Ordinal)) : "")}{Constraints((type as TypeDeclarationSyntax)?.ConstraintClauses)}";
            if (type is EnumDeclarationSyntax e) { foreach (var member in e.Members) yield return $"{name}: {member.Identifier.Text}"; continue; }
            var declared = (TypeDeclarationSyntax)type;
            bool contract = type is InterfaceDeclarationSyntax;
            string bare = type.Identifier.Text;
            if (declared.ParameterList is { } primary)
            {
                yield return $"{name}: public {bare}({Parameters(primary)})";
                if (type is RecordDeclarationSyntax) foreach (var x in primary.Parameters) yield return $"{name}: public {x.Type} {x.Identifier.Text} {{ get; init; }}";
            }
            foreach (var member in declared.Members)
            {
                string m = Words((contract ? new[] { "public" } : []).Concat(member.Modifiers.Select(x => x.Text)).Concat(contract && member.Modifiers.All(x => x.Text != "abstract") ? ["abstract"] : []));
                switch (member)
                {
                    case ConstructorDeclarationSyntax c: yield return $"{name}: {m} {bare}({Parameters(c.ParameterList)})"; break;
                    case MethodDeclarationSyntax f:
                        // TC の型制約は、2 回目から省いてある。
                        string where = f.ConstraintClauses.Count == 0 && f.TypeParameterList?.Parameters[0].Identifier.Text == "TC" ? " where TC : struct, IContextCoder, allows ref struct" : Constraints(f.ConstraintClauses);
                        yield return $"{name}: {m} {f.ReturnType} {f.Identifier.Text}{(f.TypeParameterList is { } g ? Generic(g) : "")}({Parameters(f.ParameterList)}){where}";
                        break;
                    case PropertyDeclarationSyntax q: yield return $"{name}: {m} {q.Type} {q.Identifier.Text} {{ get; }}"; break;
                    case IndexerDeclarationSyntax i: yield return $"{name}: {m} {i.Type} this[{string.Join(", ", i.ParameterList.Parameters)}] {{ get; }}"; break;
                    case FieldDeclarationSyntax v: yield return $"{name}: {m} {v.Declaration.Type} {v.Declaration.Variables[0].Identifier.Text}"; break;
                    default: throw new NotSupportedException(member.ToString());
                }
            }
        }

        static string Generic(TypeParameterListSyntax list) => $"<{string.Join(", ", list.Parameters.Select(p => p.Identifier.Text))}>";
        static string Parameters(ParameterListSyntax list) => string.Join(", ", list.Parameters.Select(p => Regex.Replace(p.ToString(), @"\s+", " ")));
        static string Constraints(IEnumerable<TypeParameterConstraintClauseSyntax>? clauses) => string.Concat((clauses ?? []).Select(c => " " + Regex.Replace(c.ToString(), @"\s+", " ")));
    }

    private static string Words(IEnumerable<string> words) => string.Join(' ', words.Where(w => w.Length > 0));

    // ---- 実物の側 ----

    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly NullabilityInfoContext s_nullability = new();

    private static IEnumerable<string> Actual()
    {
        Assembly[] parts = [typeof(ContextModel).Assembly, typeof(MemoryPackContextFormatter<,>).Assembly, typeof(ApexContextFormatter<,>).Assembly];
        foreach (var type in parts.SelectMany(a => a.GetExportedTypes()))
        {
            Assert.False(type.IsNested, $"入れ子の公開型: {type}");
            Assert.Equal("ContextEncDec", type.Namespace);
            string name = Name(type), bare = type.Name.Split('`')[0];
            bool byRef = type.IsByRefLike, record = type.IsValueType && type.GetMethod("PrintMembers", Declared) is not null;
            string modifiers = type.IsInterface || type.IsEnum ? "public" : type.IsValueType
                ? Words(["public", type.IsDefined(typeof(IsReadOnlyAttribute)) ? "readonly" : "", byRef ? "ref" : ""])
                : Words(["public", type is { IsAbstract: true, IsSealed: true } ? "static" : type.IsAbstract ? "abstract" : type.IsSealed ? "sealed" : ""]);
            string kind = type.IsInterface ? "interface" : type.IsEnum ? "enum" : type.IsValueType ? "struct" : "class";
            // 中だけで使うインターフェースと、record が自動で足すものは省く。
            var bases = type.IsEnum ? [] : type.GetInterfaces().Where(i => i.IsVisible && !record).Except(type.BaseType?.GetInterfaces() ?? [])
                .Concat(type.BaseType is { } b && b != typeof(object) && b != typeof(ValueType) ? [b] : []).Select(Name).Order(StringComparer.Ordinal).ToArray();
            yield return $"{modifiers} {kind} {name}{(bases.Length > 0 ? " : " + string.Join(", ", bases) : "")}{Constraints(type.GetGenericArguments())}";
            if (type.IsEnum) { foreach (string value in Enum.GetNames(type)) yield return $"{name}: {value}"; continue; }

            // 基底型とインターフェースの約束を実装するメンバーは、型の行に含まれているので省く。
            var promised = type.IsInterface ? [] : type.GetInterfaces().SelectMany(i => i.GetMethods()).Select(m => (m.Name, m.GetParameters().Length)).ToHashSet();
            bool Skips(MethodBase m) => !(m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly) || m.IsDefined(typeof(CompilerGeneratedAttribute)) && record
                || m is MethodInfo f && (promised.Contains((f.Name, f.GetParameters().Length)) || f.GetBaseDefinition() != f);
            foreach (var member in type.GetMembers(Declared))
            {
                switch (member)
                {
                    case ConstructorInfo c when !Skips(c):
                        if (type.IsAbstract && c.GetParameters().Length == 0) break;      // 抽象クラスでは、書かなくても付く
                        yield return $"{name}: {Access(c)} {bare}({Parameters(c)})";
                        break;
                    case MethodInfo f when !Skips(f) && !f.IsSpecialName:
                        yield return $"{name}: {Access(f)} {TypeName(f.ReturnType, s_nullability.Create(f.ReturnParameter))}{Mark(f.ReturnParameter)} {f.Name}{Generic(f)}({(f.IsDefined(typeof(ExtensionAttribute)) ? "this " : "")}{Parameters(f)}){Constraints(f.GetGenericArguments())}";
                        break;
                    case PropertyInfo p when p.GetMethod is { } get && (!Skips(get) || record && get.IsPublic && p.SetMethod is not null):
                        string set = p.SetMethod is { } s && (s.IsPublic || s.IsFamily) ? s.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)) ? " init;" : " set;" : "";
                        string title = p.GetIndexParameters() is { Length: > 0 } index ? $"this[{string.Join(", ", index.Select(x => $"{TypeName(x.ParameterType, null)} {x.Name}"))}]" : p.Name;
                        yield return $"{name}: {Access(get)} {TypeName(p.PropertyType, s_nullability.Create(p))} {title} {{ get;{set} }}";
                        break;
                    case FieldInfo v when v.IsPublic || v.IsFamily || v.IsFamilyOrAssembly:
                        yield return $"{name}: {(v.IsPublic ? "public" : "protected")} {TypeName(v.FieldType, null)} {v.Name}";
                        break;
                    case EventInfo or Type { IsNestedPublic: true }: throw new NotSupportedException(member.ToString());
                }
            }
        }
    }

    private static string Access(MethodBase m) =>
        Words([m.IsPublic ? "public" : "protected", m.IsStatic ? "static" : "", m.IsAbstract ? "abstract" : m is { IsVirtual: true, IsFinal: false } ? "virtual" : ""]);

    private static string Generic(MethodInfo f) => f.IsGenericMethod ? $"<{string.Join(", ", f.GetGenericArguments().Select(a => a.Name))}>" : "";

    private static string Parameters(MethodBase m) => string.Join(", ", m.GetParameters().Select(p =>
    {
        var type = p.ParameterType;
        string mode = !type.IsByRef ? "" : p.IsOut ? "out " : p.IsIn || p.IsDefined(typeof(IsReadOnlyAttribute)) ? "in " : "ref ";
        if (type.IsByRef) type = type.GetElementType()!;
        // out の「見つからなければ null」は、属性で表してある。
        string text = $"{mode}{(p.IsOut ? TypeName(type, null) : TypeName(type, s_nullability.Create(p)) + Mark(p))} {p.Name}";
        if (!p.HasDefaultValue) return text;
        object? value = p.DefaultValue;
        return text + " = " + (type.IsEnum ? $"{type.Name}.{Enum.GetName(type, value!)}" : value is null ? type.IsValueType && Nullable.GetUnderlyingType(type) is null ? "default" : "null" : value is bool b ? b ? "true" : "false" : value.ToString());
    }));

    private static string Name(Type type) => TypeName(type, null);

    private static string TypeName(Type type, NullabilityInfo? info)
    {
        if (Nullable.GetUnderlyingType(type) is { } inner) return Name(inner) + "?";
        // 型引数そのものは、制約がないと「?」がなくても null あり得ると報告されるので、Mark で別に調べる。
        string mark = info is null || type.IsValueType || type.IsGenericParameter ? "" : info.ReadState == NullabilityState.Nullable ? "?" : "";
        if (type.IsArray) return TypeName(type.GetElementType()!, info?.ElementType) + "[]" + mark;
        string name = type switch
        {
            _ when type == typeof(void) => "void", _ when type == typeof(int) => "int", _ when type == typeof(uint) => "uint", _ when type == typeof(long) => "long",
            _ when type == typeof(ulong) => "ulong", _ when type == typeof(byte) => "byte", _ when type == typeof(bool) => "bool", _ when type == typeof(string) => "string", _ when type == typeof(double) => "double",
            _ => type.Name.Split('`')[0],
        };
        if (!type.IsGenericType) return name + mark;
        var arguments = type.GetGenericArguments();
        return $"{name}<{string.Join(", ", arguments.Select((a, i) => TypeName(a, info?.GenericTypeArguments.ElementAtOrDefault(i))))}>{mark}";
    }

    /// <summary>型引数そのものの型に「?」が付いているか。</summary>
    private static string Mark(ParameterInfo p)
    {
        var type = p.ParameterType.IsByRef ? p.ParameterType.GetElementType()! : p.ParameterType;
        return type.IsGenericParameter && NullableFlag(p.CustomAttributes, p.Member) == 2 ? "?" : "";
    }

    /// <summary>コンパイラーが付ける null の印。0 = 不明、1 = null なし、2 = null あり。なければ、外側の印を見る。</summary>
    private static byte NullableFlag(IEnumerable<CustomAttributeData> own, MemberInfo? outer)
    {
        if (own.FirstOrDefault(x => x.AttributeType.Name == "NullableAttribute") is { } mark)
            return mark.ConstructorArguments[0].Value is byte one ? one : (byte)((IReadOnlyList<CustomAttributeTypedArgument>)mark.ConstructorArguments[0].Value!)[0].Value!;
        for (; outer is not null; outer = outer.DeclaringType)
            if (outer.CustomAttributes.FirstOrDefault(x => x.AttributeType.Name == "NullableContextAttribute") is { } context) return (byte)context.ConstructorArguments[0].Value!;
        return 0;
    }

    private static string Constraints(Type[] arguments) => string.Concat(arguments.Where(a => a.IsGenericParameter).Select(a =>
    {
        var flags = a.GenericParameterAttributes;
        bool isStruct = flags.HasFlag(GenericParameterAttributes.NotNullableValueTypeConstraint);
        List<string> all = [];
        if (isStruct) all.Add("struct");
        if (!isStruct && NullableFlag(a.CustomAttributes, (MemberInfo?)a.DeclaringMethod ?? a.DeclaringType) == 1 && a.GetGenericParameterConstraints().Length == 0) all.Add("notnull");
        all.AddRange(a.GetGenericParameterConstraints().Where(c => c != typeof(ValueType)).Select(Name));
        if (!isStruct && flags.HasFlag(GenericParameterAttributes.DefaultConstructorConstraint)) all.Add("new()");
        if (flags.HasFlag(GenericParameterAttributes.AllowByRefLike)) all.Add("allows ref struct");
        return all.Count == 0 ? "" : $" where {a.Name} : {string.Join(", ", all)}";
    }));
}
