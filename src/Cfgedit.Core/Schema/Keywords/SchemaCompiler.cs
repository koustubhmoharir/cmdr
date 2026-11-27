namespace Cfgedit.Core.Schema.Keywords;

/// <summary>A keyword's name, the factory that compiles its value, and the vocabulary it belongs to (every vocabulary for draft-04 to draft-07).</summary>
internal sealed record KeywordDefinition(string Name, KeywordFactory Compile, Vocabularies Vocabulary = Vocabularies.All);

/// <summary>
/// The keyword tables, one per dialect, in evaluation order: in-place applicators first (<c>$ref</c>, <c>$dynamicRef</c>, <c>$recursiveRef</c>,
/// <c>allOf</c>, <c>anyOf</c>, <c>oneOf</c>, <c>not</c>, <c>if</c>), then the applicators that apply to children, then the assertions on the
/// instance itself, and the <c>unevaluated*</c> keywords last, since they read the annotations of everything before them.
/// <c>additionalProperties</c> and <c>additionalItems</c> come after the keywords they depend on. Draft-04 has no <c>const</c>, <c>contains</c>,
/// <c>propertyNames</c>, the numeric exclusive keywords or <c>if</c>. Draft-04 to draft-07 have no vocabularies; in 2019-09 and 2020-12 each entry
/// names its vocabulary, and the compiler leaves out the entries of inactive vocabularies.
/// </summary>
internal static class KeywordTables
{
    private static readonly IReadOnlyList<KeywordDefinition> Draft4Table =
    [
        new("allOf", AllOfKeyword.Compile),
        new("anyOf", AnyOfKeyword.Compile),
        new("oneOf", OneOfKeyword.Compile),
        new("not", NotKeyword.Compile),
        new("properties", PropertiesKeyword.Compile),
        new("patternProperties", PatternPropertiesKeyword.Compile),
        new("additionalProperties", AdditionalPropertiesKeyword.Compile),
        new("items", ItemsKeyword.Compile),
        new("additionalItems", AdditionalItemsKeyword.Compile),
        new("dependencies", DependenciesKeyword.Compile),
        new("type", TypeKeyword.Compile),
        new("enum", AllowedValuesKeyword.CompileEnum),
        new("multipleOf", MultipleOfKeyword.Compile),
        new("maximum", NumericBoundKeyword.Maximum),
        new("minimum", NumericBoundKeyword.Minimum),
        new("maxLength", SizeKeyword.MaxLength),
        new("minLength", SizeKeyword.MinLength),
        new("pattern", PatternKeyword.Compile),
        new("format", FormatKeyword.Compile),
        new("maxItems", SizeKeyword.MaxItems),
        new("minItems", SizeKeyword.MinItems),
        new("uniqueItems", UniqueItemsKeyword.Compile),
        new("maxProperties", SizeKeyword.MaxProperties),
        new("minProperties", SizeKeyword.MinProperties),
        new("required", RequiredKeyword.Compile),
    ];

    private static readonly IReadOnlyList<KeywordDefinition> Draft6Table =
    [
        new("allOf", AllOfKeyword.Compile),
        new("anyOf", AnyOfKeyword.Compile),
        new("oneOf", OneOfKeyword.Compile),
        new("not", NotKeyword.Compile),
        new("properties", PropertiesKeyword.Compile),
        new("patternProperties", PatternPropertiesKeyword.Compile),
        new("additionalProperties", AdditionalPropertiesKeyword.Compile),
        new("items", ItemsKeyword.Compile),
        new("additionalItems", AdditionalItemsKeyword.Compile),
        new("contains", ContainsKeyword.Compile),
        new("propertyNames", PropertyNamesKeyword.Compile),
        new("dependencies", DependenciesKeyword.Compile),
        new("type", TypeKeyword.Compile),
        new("enum", AllowedValuesKeyword.CompileEnum),
        new("const", AllowedValuesKeyword.CompileConst),
        new("multipleOf", MultipleOfKeyword.Compile),
        new("maximum", NumericBoundKeyword.Maximum),
        new("exclusiveMaximum", NumericBoundKeyword.ExclusiveMaximum),
        new("minimum", NumericBoundKeyword.Minimum),
        new("exclusiveMinimum", NumericBoundKeyword.ExclusiveMinimum),
        new("maxLength", SizeKeyword.MaxLength),
        new("minLength", SizeKeyword.MinLength),
        new("pattern", PatternKeyword.Compile),
        new("format", FormatKeyword.Compile),
        new("maxItems", SizeKeyword.MaxItems),
        new("minItems", SizeKeyword.MinItems),
        new("uniqueItems", UniqueItemsKeyword.Compile),
        new("maxProperties", SizeKeyword.MaxProperties),
        new("minProperties", SizeKeyword.MinProperties),
        new("required", RequiredKeyword.Compile),
    ];

    private static readonly IReadOnlyList<KeywordDefinition> Draft7Table =
    [
        new("allOf", AllOfKeyword.Compile),
        new("anyOf", AnyOfKeyword.Compile),
        new("oneOf", OneOfKeyword.Compile),
        new("not", NotKeyword.Compile),
        new("if", IfKeyword.Compile),
        new("properties", PropertiesKeyword.Compile),
        new("patternProperties", PatternPropertiesKeyword.Compile),
        new("additionalProperties", AdditionalPropertiesKeyword.Compile),
        new("items", ItemsKeyword.Compile),
        new("additionalItems", AdditionalItemsKeyword.Compile),
        new("contains", ContainsKeyword.Compile),
        new("propertyNames", PropertyNamesKeyword.Compile),
        new("dependencies", DependenciesKeyword.Compile),
        new("type", TypeKeyword.Compile),
        new("enum", AllowedValuesKeyword.CompileEnum),
        new("const", AllowedValuesKeyword.CompileConst),
        new("multipleOf", MultipleOfKeyword.Compile),
        new("maximum", NumericBoundKeyword.Maximum),
        new("exclusiveMaximum", NumericBoundKeyword.ExclusiveMaximum),
        new("minimum", NumericBoundKeyword.Minimum),
        new("exclusiveMinimum", NumericBoundKeyword.ExclusiveMinimum),
        new("maxLength", SizeKeyword.MaxLength),
        new("minLength", SizeKeyword.MinLength),
        new("pattern", PatternKeyword.Compile),
        new("format", FormatKeyword.Compile),
        new("maxItems", SizeKeyword.MaxItems),
        new("minItems", SizeKeyword.MinItems),
        new("uniqueItems", UniqueItemsKeyword.Compile),
        new("maxProperties", SizeKeyword.MaxProperties),
        new("minProperties", SizeKeyword.MinProperties),
        new("required", RequiredKeyword.Compile),
    ];

    private const Vocabularies Core = Vocabularies.Core;
    private const Vocabularies Applicator = Vocabularies.Applicator;
    private const Vocabularies Validation = Vocabularies.Validation;
    private const Vocabularies Unevaluated = Vocabularies.Unevaluated;
    private const Vocabularies Format = Vocabularies.Format;
    private const Vocabularies FormatAssertion = Vocabularies.FormatAssertion;

    // 2019-09: unevaluatedItems and unevaluatedProperties are in the applicator vocabulary, and dependentRequired in validation.
    private static readonly IReadOnlyList<KeywordDefinition> Draft201909Table =
    [
        new("$ref", RefKeyword.Compile, Core),
        new("$recursiveRef", RecursiveRefKeyword.Compile, Core),
        new("allOf", AllOfKeyword.Compile, Applicator),
        new("anyOf", AnyOfKeyword.Compile, Applicator),
        new("oneOf", OneOfKeyword.Compile, Applicator),
        new("not", NotKeyword.Compile, Applicator),
        new("if", IfKeyword.Compile, Applicator),
        new("dependentSchemas", DependentSchemasKeyword.Compile, Applicator),
        new("properties", PropertiesKeyword.Compile, Applicator),
        new("patternProperties", PatternPropertiesKeyword.Compile, Applicator),
        new("additionalProperties", AdditionalPropertiesKeyword.Compile, Applicator),
        new("items", ItemsKeyword.Compile, Applicator),
        new("additionalItems", AdditionalItemsKeyword.Compile, Applicator),
        new("contains", ContainsKeyword.Compile, Applicator),
        new("propertyNames", PropertyNamesKeyword.Compile, Applicator),
        new("type", TypeKeyword.Compile, Validation),
        new("enum", AllowedValuesKeyword.CompileEnum, Validation),
        new("const", AllowedValuesKeyword.CompileConst, Validation),
        new("multipleOf", MultipleOfKeyword.Compile, Validation),
        new("maximum", NumericBoundKeyword.Maximum, Validation),
        new("exclusiveMaximum", NumericBoundKeyword.ExclusiveMaximum, Validation),
        new("minimum", NumericBoundKeyword.Minimum, Validation),
        new("exclusiveMinimum", NumericBoundKeyword.ExclusiveMinimum, Validation),
        new("maxLength", SizeKeyword.MaxLength, Validation),
        new("minLength", SizeKeyword.MinLength, Validation),
        new("pattern", PatternKeyword.Compile, Validation),
        new("format", FormatKeyword.Compile, Format | FormatAssertion),
        new("maxItems", SizeKeyword.MaxItems, Validation),
        new("minItems", SizeKeyword.MinItems, Validation),
        new("uniqueItems", UniqueItemsKeyword.Compile, Validation),
        new("maxContains", ContainsBoundKeyword.CompileMaximum, Validation),
        new("minContains", ContainsBoundKeyword.CompileMinimum, Validation),
        new("maxProperties", SizeKeyword.MaxProperties, Validation),
        new("minProperties", SizeKeyword.MinProperties, Validation),
        new("required", RequiredKeyword.Compile, Validation),
        new("dependentRequired", DependentRequiredKeyword.Compile, Validation),
        new("unevaluatedItems", UnevaluatedItemsKeyword.Compile, Applicator),
        new("unevaluatedProperties", UnevaluatedPropertiesKeyword.Compile, Applicator),
    ];

    // 2020-12: prefixItems is the tuple, and items applies after it. The unevaluated keywords have their own vocabulary.
    private static readonly IReadOnlyList<KeywordDefinition> Draft202012Table =
    [
        new("$ref", RefKeyword.Compile, Core),
        new("$dynamicRef", DynamicRefKeyword.Compile, Core),
        new("allOf", AllOfKeyword.Compile, Applicator),
        new("anyOf", AnyOfKeyword.Compile, Applicator),
        new("oneOf", OneOfKeyword.Compile, Applicator),
        new("not", NotKeyword.Compile, Applicator),
        new("if", IfKeyword.Compile, Applicator),
        new("dependentSchemas", DependentSchemasKeyword.Compile, Applicator),
        new("prefixItems", PrefixItemsKeyword.Compile, Applicator),
        new("items", ItemsAfterPrefixKeyword.Compile, Applicator),
        new("contains", ContainsKeyword.Compile, Applicator),
        new("properties", PropertiesKeyword.Compile, Applicator),
        new("patternProperties", PatternPropertiesKeyword.Compile, Applicator),
        new("additionalProperties", AdditionalPropertiesKeyword.Compile, Applicator),
        new("propertyNames", PropertyNamesKeyword.Compile, Applicator),
        new("type", TypeKeyword.Compile, Validation),
        new("enum", AllowedValuesKeyword.CompileEnum, Validation),
        new("const", AllowedValuesKeyword.CompileConst, Validation),
        new("multipleOf", MultipleOfKeyword.Compile, Validation),
        new("maximum", NumericBoundKeyword.Maximum, Validation),
        new("exclusiveMaximum", NumericBoundKeyword.ExclusiveMaximum, Validation),
        new("minimum", NumericBoundKeyword.Minimum, Validation),
        new("exclusiveMinimum", NumericBoundKeyword.ExclusiveMinimum, Validation),
        new("maxLength", SizeKeyword.MaxLength, Validation),
        new("minLength", SizeKeyword.MinLength, Validation),
        new("pattern", PatternKeyword.Compile, Validation),
        new("format", FormatKeyword.Compile, Format | FormatAssertion),
        new("maxItems", SizeKeyword.MaxItems, Validation),
        new("minItems", SizeKeyword.MinItems, Validation),
        new("uniqueItems", UniqueItemsKeyword.Compile, Validation),
        new("maxContains", ContainsBoundKeyword.CompileMaximum, Validation),
        new("minContains", ContainsBoundKeyword.CompileMinimum, Validation),
        new("maxProperties", SizeKeyword.MaxProperties, Validation),
        new("minProperties", SizeKeyword.MinProperties, Validation),
        new("required", RequiredKeyword.Compile, Validation),
        new("dependentRequired", DependentRequiredKeyword.Compile, Validation),
        new("unevaluatedItems", UnevaluatedItemsKeyword.Compile, Unevaluated),
        new("unevaluatedProperties", UnevaluatedPropertiesKeyword.Compile, Unevaluated),
    ];

    /// <summary>The keyword table of a dialect.</summary>
    public static IReadOnlyList<KeywordDefinition> For(SchemaDialect dialect) => dialect switch
    {
        SchemaDialect.Draft4 => Draft4Table,
        SchemaDialect.Draft6 => Draft6Table,
        SchemaDialect.Draft7 => Draft7Table,
        SchemaDialect.Draft201909 => Draft201909Table,
        SchemaDialect.Draft202012 => Draft202012Table,
        _ => throw new ArgumentOutOfRangeException(nameof(dialect), dialect, null),
    };
}

/// <summary>Compiles the keywords of a schema object.</summary>
internal static class SchemaCompiler
{
    /// <summary>Compiles the keywords of the object at <paramref name="location"/>, leaving out the keywords of inactive vocabularies. A boolean schema has none.</summary>
    public static IReadOnlyList<SchemaKeyword> Compile(SchemaLocation location, SchemaIndex index)
    {
        Instance json = location.Json;
        if (json.Kind != InstanceKind.Object)
        {
            return [];
        }

        var context = new CompileContext(index, location);

        // In draft-04 to draft-07 a $ref replaces every sibling keyword. From 2019-09 it is an applicator beside them.
        if (location.Dialect is not (SchemaDialect.Draft201909 or SchemaDialect.Draft202012)
            && json.TryGetMember("$ref", out Instance? reference))
        {
            return [RefKeyword.Compile(context, reference)];
        }

        var keywords = new List<SchemaKeyword>();
        foreach (KeywordDefinition definition in KeywordTables.For(location.Dialect))
        {
            if ((definition.Vocabulary & location.Vocabularies) == 0)
            {
                continue;
            }

            if (json.TryGetMember(definition.Name, out Instance? value)
                && definition.Compile(context, value) is { } keyword)
            {
                keywords.Add(keyword);
            }
        }

        // The deprecation keyword stands for both deprecated and deprecationMessage, so a node gets one of it.
        if (DeprecatedKeyword.Compile(context, json) is { } deprecation)
        {
            keywords.Add(deprecation);
        }

        return keywords;
    }
}
