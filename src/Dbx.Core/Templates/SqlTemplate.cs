using System.Text;

namespace Dbx.Core.Templates;

/// <summary>
/// A parsed SQL template: static SQL text with <c>{{placeholders}}</c>. A template is parsed once
/// and rendered for each dialect and set of variables.
/// </summary>
/// <remarks>
/// Placeholder forms: <c>{{name}}</c> quotes a name as an identifier; <c>{{.key}}</c> does the same
/// with a variable; <c>{{#text}}</c> and <c>{{.#key}}</c> write a text value; <c>{{.^key}}</c> writes a
/// variable unquoted; <c>{{^keyword}}</c> maps a keyword; <c>{{@p}}</c> is a SQL parameter. A <c>%</c>
/// directly beside <c>{{@p}}</c>, <c>{{#text}}</c> or <c>{{.#key}}</c> makes a LIKE pattern. <c>\{{</c>
/// is a literal <c>{{</c>. This is a port of the Go <c>sqla</c> template processor.
/// </remarks>
public sealed class SqlTemplate
{
    private readonly List<string> _staticParts;
    private readonly List<string> _placeholders;

    private SqlTemplate(string text, List<string> staticParts, List<string> placeholders)
    {
        Text = text;
        _staticParts = staticParts;
        _placeholders = placeholders;
    }

    /// <summary>The template text as it was parsed.</summary>
    public string Text { get; }

    /// <summary>
    /// Parses a template. Text without <c>{{</c> is accepted unchanged. A backslash before <c>{{</c> is
    /// removed and makes the <c>{{</c> literal.
    /// </summary>
    /// <param name="text">The template text.</param>
    /// <returns>The parsed template.</returns>
    /// <exception cref="SqlTemplateException">A <c>{{</c> has no closing <c>}}</c>, or contains another <c>{{</c>.</exception>
    public static SqlTemplate Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var staticParts = new List<string>();
        var placeholders = new List<string>();
        var current = new StringBuilder();

        int i = 0;
        while (i < text.Length)
        {
            // An escaped "{{" is copied as literal text. The check reads three characters, so it needs i + 2 < Length.
            if (text[i] == '\\' && i + 2 < text.Length && text[i + 1] == '{' && text[i + 2] == '{')
            {
                current.Append("{{");
                i += 3;
                continue;
            }

            if (text[i] == '{' && i + 1 < text.Length && text[i + 1] == '{')
            {
                int placeholderStart = i + 2;
                int close = text.IndexOf("}}", placeholderStart, StringComparison.Ordinal);
                if (close < 0)
                {
                    throw UnclosedError(text, i);
                }

                string inner = text.Substring(placeholderStart, close - placeholderStart);
                if (inner.Contains("{{", StringComparison.Ordinal))
                {
                    throw NestedError(text, i);
                }

                int afterClose = close + 2;

                // A % directly beside an eligible placeholder moves into the placeholder, so that it
                // is the value's wildcard and not SQL text.
                if (IsLikeEligible(inner))
                {
                    bool havePre = current.Length > 0 && current[current.Length - 1] == '%';
                    bool havePost = afterClose < text.Length && text[afterClose] == '%';
                    if (havePre)
                    {
                        current.Length -= 1;
                        inner = "%" + inner;
                    }

                    if (havePost)
                    {
                        inner += "%";
                        afterClose++;
                    }
                }

                staticParts.Add(current.ToString());
                current.Clear();
                placeholders.Add(inner);
                i = afterClose;
                continue;
            }

            current.Append(text[i]);
            i++;
        }

        staticParts.Add(current.ToString());
        return new SqlTemplate(text, staticParts, placeholders);
    }

    /// <summary>
    /// Builds a string from the static parts, calling the replacer for each placeholder in order. A
    /// placeholder for which the replacer returns null is kept as <c>{{…}}</c>, with the <c>%</c> marks
    /// it absorbed.
    /// </summary>
    /// <param name="replacer">Gives the text for a placeholder, or null to keep it.</param>
    /// <returns>The transformed text.</returns>
    public string Transform(Func<string, string?> replacer)
    {
        ArgumentNullException.ThrowIfNull(replacer);

        var result = new StringBuilder();
        for (int i = 0; i < _staticParts.Count; i++)
        {
            result.Append(_staticParts[i]);
            if (i >= _placeholders.Count)
            {
                continue;
            }

            string placeholder = _placeholders[i];
            string? replaced = replacer(placeholder);
            if (replaced is not null)
            {
                result.Append(replaced);
                continue;
            }

            result.Append("{{").Append(placeholder).Append("}}");
        }

        return result.ToString();
    }

    /// <summary>
    /// Renders the template for a dialect: the placeholders become SQL text, and the parameters they
    /// declare are collected in <see cref="SqlRender.Parameters"/>. A missing or unused variable is
    /// reported in the result, not thrown.
    /// </summary>
    /// <param name="dialect">The dialect to write the SQL for.</param>
    /// <param name="variables">The variables that the <c>{{.…}}</c> placeholders refer to.</param>
    /// <returns>The rendered SQL and what it needs.</returns>
    public SqlRender Render(ISqlDialect dialect, IReadOnlyDictionary<string, string> variables)
    {
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(variables);

        var state = new RenderState(_placeholders);
        string sql = Transform(placeholder => state.Resolve(placeholder, dialect, variables));

        var missing = state.Missing.Distinct(StringComparer.Ordinal).ToList();
        var unused = variables.Keys.Where(key => !state.Used.Contains(key)).ToList();
        unused.Sort(StringComparer.Ordinal);

        return new SqlRender(
            sql,
            missing.AsReadOnly(),
            unused.AsReadOnly(),
            new TemplateParameters(dialect, state.Slots.AsReadOnly()));
    }

    /// <summary>
    /// Whether a placeholder can absorb the <c>%</c> marks beside it: <c>@p</c>, <c>#text</c> and <c>.#key</c>.
    /// </summary>
    /// <param name="inner">The text between the braces.</param>
    /// <returns>True for those forms.</returns>
    private static bool IsLikeEligible(string inner) =>
        inner.StartsWith('@') || inner.StartsWith('#') || inner.StartsWith(".#", StringComparison.Ordinal);

    /// <summary>
    /// Strips the absorbed <c>%</c> marks from a placeholder, giving the core text, and reports which
    /// sides had one.
    /// </summary>
    /// <param name="placeholder">The placeholder, with any absorbed marks.</param>
    /// <param name="havePre">True when the placeholder starts with <c>%</c>.</param>
    /// <param name="havePost">True when the placeholder ends with <c>%</c>.</param>
    /// <returns>The core text: the placeholder without the marks.</returns>
    private static string CoreOf(string placeholder, out bool havePre, out bool havePost)
    {
        havePre = placeholder.StartsWith('%');
        havePost = placeholder.EndsWith('%');
        string core = placeholder;
        if (havePre)
        {
            core = core[1..];
        }

        if (havePost && core.Length > 0)
        {
            core = core[..^1];
        }

        return core;
    }

    /// <summary>
    /// Gives the LIKE kind for the sides that had a <c>%</c>.
    /// </summary>
    /// <param name="havePre">True when there was a <c>%</c> before the value.</param>
    /// <param name="havePost">True when there was a <c>%</c> after the value.</param>
    /// <returns>The LIKE pattern.</returns>
    private static LikePattern PatternOf(bool havePre, bool havePost) => (havePre, havePost) switch
    {
        (true, true) => LikePattern.Contains,
        (true, false) => LikePattern.Suffix,
        (false, true) => LikePattern.Prefix,
        _ => LikePattern.None,
    };

    /// <summary>
    /// Works out the line and column (both 1-based) of a character offset. A line ends at <c>\n</c>,
    /// <c>\r\n</c> or a lone <c>\r</c>; the column counts UTF-16 characters.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="offset">The offset of the character.</param>
    /// <returns>The line and the column.</returns>
    private static (int Line, int Column) PositionOf(string text, int offset)
    {
        int line = 1;
        int lineStart = 0;
        for (int j = 0; j < offset; j++)
        {
            if (text[j] == '\n')
            {
                line++;
                lineStart = j + 1;
            }
            else if (text[j] == '\r' && !(j + 1 < text.Length && text[j + 1] == '\n'))
            {
                line++;
                lineStart = j + 1;
            }
        }

        return (line, offset - lineStart + 1);
    }

    private static SqlTemplateException UnclosedError(string text, int offset)
    {
        (int line, int column) = PositionOf(text, offset);
        return new SqlTemplateException(
            "unclosed placeholder '{{' at line " + line + ", column " + column,
            offset);
    }

    private static SqlTemplateException NestedError(string text, int offset)
    {
        (int line, int column) = PositionOf(text, offset);
        return new SqlTemplateException(
            "nested placeholders are not supported: the placeholder at line " + line + ", column " + column + " contains '{{'",
            offset);
    }

    /// <summary>
    /// The state of one render: the parameter slots made so far, the variables used and missing, and
    /// the names taken by the parameters.
    /// </summary>
    private sealed class RenderState
    {
        private readonly HashSet<string> _explicitNames = new(StringComparer.Ordinal);
        private readonly HashSet<string> _assignedNames = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<int>> _indicesByName = new(StringComparer.Ordinal);

        /// <summary>
        /// Starts a render. A name written as <c>@name</c> in any placeholder is taken by that
        /// parameter, so a generated name never equals it.
        /// </summary>
        /// <param name="placeholders">The placeholders of the template.</param>
        internal RenderState(IEnumerable<string> placeholders)
        {
            foreach (string placeholder in placeholders)
            {
                string core = CoreOf(placeholder, out _, out _);
                if (core.StartsWith('@'))
                {
                    _explicitNames.Add(core[1..]);
                }
            }
        }

        /// <summary>The parameter slots, in the order they were first used.</summary>
        internal List<ParameterSlot> Slots { get; } = new();

        /// <summary>The variables the template referred to that were not supplied, in order of use.</summary>
        internal List<string> Missing { get; } = new();

        /// <summary>The variables the template referred to that were supplied.</summary>
        internal HashSet<string> Used { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Gives the SQL text for one placeholder.
        /// </summary>
        /// <param name="placeholder">The placeholder, with any absorbed <c>%</c> marks.</param>
        /// <param name="dialect">The dialect to write for.</param>
        /// <param name="variables">The variables supplied by the caller.</param>
        /// <returns>The SQL text, or null when a variable is missing, so that the placeholder is kept.</returns>
        internal string? Resolve(string placeholder, ISqlDialect dialect, IReadOnlyDictionary<string, string> variables)
        {
            string core = CoreOf(placeholder, out bool havePre, out bool havePost);
            bool like = havePre || havePost;
            LikePattern pattern = PatternOf(havePre, havePost);

            if (core.StartsWith('.'))
            {
                string keyExpr = core[1..];
                if (keyExpr.StartsWith('^'))
                {
                    // Literal: the variable inserted without quoting.
                    return Find(keyExpr[1..], variables, out string literal) ? literal : null;
                }

                if (keyExpr.StartsWith('#'))
                {
                    // A text value of a variable.
                    if (!Find(keyExpr[1..], variables, out string value))
                    {
                        return null;
                    }

                    return like ? dialect.MakeLikePattern(value, pattern, quotesAndEscapeChar: true) : dialect.QuoteValue(value);
                }

                // A variable quoted as an identifier.
                return Find(keyExpr, variables, out string ident) ? dialect.QuoteIdentifier(ident) : null;
            }

            if (core.StartsWith('#'))
            {
                string text = core[1..];
                return like ? dialect.MakeLikePattern(text, pattern, quotesAndEscapeChar: true) : dialect.QuoteValue(text);
            }

            if (core.StartsWith('^'))
            {
                return dialect.MapKeyword(core[1..]);
            }

            if (core.StartsWith('@'))
            {
                (string sqlName, int index) = SlotFor(core[1..], pattern);
                string paramText = dialect.MakeParameter(sqlName, index);
                return like ? paramText + " escape '\\'" : paramText;
            }

            return dialect.QuoteIdentifier(core);
        }

        /// <summary>
        /// Looks up a variable, recording it as used when found and as missing when not.
        /// </summary>
        /// <param name="key">The variable name.</param>
        /// <param name="variables">The variables supplied by the caller.</param>
        /// <param name="value">The value when found.</param>
        /// <returns>True when the variable was supplied.</returns>
        private bool Find(string key, IReadOnlyDictionary<string, string> variables, out string value)
        {
            if (variables.TryGetValue(key, out string? found))
            {
                Used.Add(key);
                value = found;
                return true;
            }

            Missing.Add(key);
            value = string.Empty;
            return false;
        }

        /// <summary>
        /// Finds the slot of a parameter with the same name and LIKE kind, or creates one. Creating one takes a name: the plain name for the first use of the parameter, otherwise
        /// <c>name_n</c> with the first n that no explicit name and no earlier slot uses.
        /// </summary>
        /// <param name="name">The template-level name, as written after <c>@</c>.</param>
        /// <param name="pattern">The LIKE kind of this use.</param>
        /// <returns>The SQL name and the zero-based index of the slot.</returns>
        private (string SqlName, int Index) SlotFor(string name, LikePattern pattern)
        {
            if (!_indicesByName.TryGetValue(name, out List<int>? indices))
            {
                indices = new List<int>();
                _indicesByName[name] = indices;
            }

            foreach (int index in indices)
            {
                if (Slots[index].LikePattern == pattern)
                {
                    return (Slots[index].SqlName, index);
                }
            }

            string sqlName = ChooseSqlName(name, indices.Count);
            _assignedNames.Add(sqlName);
            int slotIndex = Slots.Count;
            Slots.Add(new ParameterSlot(name, sqlName, slotIndex, pattern));
            indices.Add(slotIndex);
            return (sqlName, slotIndex);
        }

        /// <summary>
        /// Chooses the SQL name for a new slot of a parameter.
        /// </summary>
        /// <param name="name">The template-level name.</param>
        /// <param name="existingCount">How many slots the name already has.</param>
        /// <returns>The plain name for the first slot; otherwise <c>name_n</c> for the first free n.</returns>
        private string ChooseSqlName(string name, int existingCount)
        {
            if (existingCount == 0)
            {
                return name;
            }

            for (int suffix = existingCount; ; suffix++)
            {
                string candidate = name + "_" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!_explicitNames.Contains(candidate) && !_assignedNames.Contains(candidate))
                {
                    return candidate;
                }
            }
        }
    }
}
