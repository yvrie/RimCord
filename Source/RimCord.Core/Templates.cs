using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace RimCord.Core
{
    public enum PrivacyCategory
    {
        None, ColonyName, FactionName, PawnNames, Population, Wealth, Biome, Temperature, Storyteller,
        Difficulty, ModCount, Dlc, Activity, Events, SessionTime, Buttons
    }

    public enum PrivacyMode { Normal, Quick, Generic, Disabled }

    public sealed class PrivacySettings
    {
        private readonly HashSet<PrivacyCategory> hidden = new HashSet<PrivacyCategory>();

        public PrivacyMode Mode = PrivacyMode.Normal;
        public bool AnonymizeNames;

        public static readonly PrivacyCategory[] Toggleable =
        {
            PrivacyCategory.ColonyName, PrivacyCategory.FactionName, PrivacyCategory.PawnNames, PrivacyCategory.Population,
            PrivacyCategory.Wealth, PrivacyCategory.Biome, PrivacyCategory.Temperature, PrivacyCategory.Storyteller,
            PrivacyCategory.Difficulty, PrivacyCategory.ModCount, PrivacyCategory.Dlc, PrivacyCategory.Activity,
            PrivacyCategory.Events, PrivacyCategory.SessionTime, PrivacyCategory.Buttons,
        };

        private static readonly HashSet<PrivacyCategory> QuickHidden = new HashSet<PrivacyCategory>
        {
            PrivacyCategory.ColonyName, PrivacyCategory.FactionName, PrivacyCategory.PawnNames, PrivacyCategory.Wealth,
            PrivacyCategory.ModCount, PrivacyCategory.Buttons,
        };

        public static bool IsNameCategory(PrivacyCategory c)
            => c == PrivacyCategory.ColonyName || c == PrivacyCategory.FactionName || c == PrivacyCategory.PawnNames;

        public bool GetToggle(PrivacyCategory c) => !hidden.Contains(c);

        public void SetToggle(PrivacyCategory c, bool visible)
        {
            if (visible) hidden.Remove(c); else if (c != PrivacyCategory.None) hidden.Add(c);
        }

        public bool PresenceEnabled => Mode != PrivacyMode.Disabled;
        public bool GenericOnly => Mode == PrivacyMode.Generic;

        public bool IsVisible(PrivacyCategory c)
        {
            if (c == PrivacyCategory.None) return Mode != PrivacyMode.Disabled;
            switch (Mode)
            {
                case PrivacyMode.Disabled:
                case PrivacyMode.Generic:
                    return false;
                case PrivacyMode.Quick:
                    if (QuickHidden.Contains(c)) return false;
                    break;
            }
            return !hidden.Contains(c);
        }

        public bool ShouldAnonymize(PrivacyCategory c) => AnonymizeNames && IsNameCategory(c) && IsVisible(c);

        public PrivacySettings Clone()
        {
            var p = new PrivacySettings { Mode = Mode, AnonymizeNames = AnonymizeNames };
            foreach (var c in hidden) p.hidden.Add(c);
            return p;
        }

        public IEnumerable<PrivacyCategory> Hidden => hidden;
    }

    public interface IPlaceholderSource
    {
        bool IsKnown(string name);
        string Resolve(string name);
    }

    public sealed class TemplateIssue
    {
        public TemplateIssue(string messageKey, string argument = null) { MessageKey = messageKey; Argument = argument; }
        public string MessageKey { get; }
        public string Argument { get; }
        public override string ToString() => Argument == null ? MessageKey : MessageKey + ": " + Argument;
    }

    /// <summary>
    /// Template syntax: <c>{name}</c> inserts a placeholder; <c>{a|b}</c> uses the first non-empty one;
    /// <c>[ ... ]</c> is an optional group, dropped when any placeholder inside is empty;
    /// <c>{{ }} [[ ]]</c> are literal braces. No expressions are evaluated.
    /// </summary>
    public static class TemplateEngine
    {
        public const int MaxTemplateLength = 256;
        public const int MaxGroupDepth = 4;

        private abstract class Node { }
        private sealed class Text : Node { public string Value; }
        private sealed class Placeholder : Node { public string[] Names; }
        private sealed class Group : Node { public List<Node> Children = new List<Node>(); }

        private sealed class Parsed
        {
            public List<Node> Nodes = new List<Node>();
            public List<TemplateIssue> Issues = new List<TemplateIssue>();
        }

        private static readonly Dictionary<string, Parsed> Cache = new Dictionary<string, Parsed>(StringComparer.Ordinal);
        private static readonly object CacheLock = new object();

        public static string Render(string template, IPlaceholderSource source)
        {
            if (string.IsNullOrEmpty(template)) return string.Empty;
            var parsed = Parse(template);
            var sb = new StringBuilder(template.Length + 32);
            RenderNodes(parsed.Nodes, source, sb);
            return Cleanup(sb.ToString());
        }

        public static IList<TemplateIssue> Validate(string template, Func<string, bool> isKnown)
        {
            var issues = new List<TemplateIssue>();
            if (string.IsNullOrEmpty(template)) return issues;
            var parsed = Parse(template);
            issues.AddRange(parsed.Issues);
            CheckNames(parsed.Nodes, isKnown, issues);
            return issues;
        }

        public static List<string> Names(string template)
        {
            var list = new List<string>();
            if (!string.IsNullOrEmpty(template)) CollectNames(Parse(template).Nodes, list);
            return list;
        }

        private static void CollectNames(List<Node> nodes, List<string> list)
        {
            foreach (var n in nodes)
            {
                if (n is Placeholder p) list.AddRange(p.Names);
                else if (n is Group g) CollectNames(g.Children, list);
            }
        }

        private static void CheckNames(List<Node> nodes, Func<string, bool> isKnown, List<TemplateIssue> issues)
        {
            foreach (var n in nodes)
            {
                if (n is Placeholder p)
                {
                    foreach (var name in p.Names)
                        if (!isKnown(name)) issues.Add(new TemplateIssue("RimCord_Template_UnknownPlaceholder", name));
                }
                else if (n is Group g) CheckNames(g.Children, isKnown, issues);
            }
        }

        private static bool RenderNodes(List<Node> nodes, IPlaceholderSource source, StringBuilder sb)
        {
            bool complete = true;
            foreach (var node in nodes)
            {
                switch (node)
                {
                    case Text t:
                        sb.Append(t.Value);
                        break;
                    case Placeholder p:
                        string value = null;
                        foreach (var name in p.Names)
                        {
                            value = source?.Resolve(name);
                            if (!string.IsNullOrEmpty(value)) break;
                        }
                        if (string.IsNullOrEmpty(value)) complete = false;
                        else sb.Append(value);
                        break;
                    case Group g:
                        var inner = new StringBuilder();
                        if (RenderNodes(g.Children, source, inner)) sb.Append(inner);
                        break;
                }
            }
            return complete;
        }

        private static Parsed Parse(string template)
        {
            lock (CacheLock)
            {
                if (Cache.TryGetValue(template, out var cached)) return cached;
            }

            var result = new Parsed();
            string t = template;
            if (t.Length > MaxTemplateLength)
            {
                result.Issues.Add(new TemplateIssue("RimCord_Template_TooLong", MaxTemplateLength.ToString()));
                t = t.Substring(0, MaxTemplateLength);
            }

            var stack = new Stack<List<Node>>();
            var current = result.Nodes;
            var text = new StringBuilder();

            void FlushText()
            {
                if (text.Length == 0) return;
                current.Add(new Text { Value = text.ToString() });
                text.Clear();
            }

            for (int i = 0; i < t.Length; i++)
            {
                char c = t[i];
                char next = i + 1 < t.Length ? t[i + 1] : '\0';
                if ((c == '{' || c == '}' || c == '[' || c == ']') && next == c)
                {
                    text.Append(c);
                    i++;
                    continue;
                }
                switch (c)
                {
                    case '{':
                        int close = t.IndexOf('}', i + 1);
                        if (close < 0)
                        {
                            result.Issues.Add(new TemplateIssue("RimCord_Template_UnclosedBrace"));
                            text.Append(t, i, t.Length - i);
                            i = t.Length;
                            break;
                        }
                        FlushText();
                        string body = t.Substring(i + 1, close - i - 1);
                        var names = new List<string>();
                        foreach (var raw in body.Split('|'))
                        {
                            string name = raw.Trim().ToLowerInvariant();
                            if (IsValidName(name)) names.Add(name);
                            else result.Issues.Add(new TemplateIssue("RimCord_Template_InvalidName", raw.Trim()));
                        }
                        if (names.Count > 0) current.Add(new Placeholder { Names = names.ToArray() });
                        i = close;
                        break;
                    case '}':
                        result.Issues.Add(new TemplateIssue("RimCord_Template_StrayBrace"));
                        break;
                    case '[':
                        if (stack.Count >= MaxGroupDepth)
                        {
                            result.Issues.Add(new TemplateIssue("RimCord_Template_TooDeep"));
                            break;
                        }
                        FlushText();
                        var group = new Group();
                        current.Add(group);
                        stack.Push(current);
                        current = group.Children;
                        break;
                    case ']':
                        if (stack.Count == 0)
                        {
                            result.Issues.Add(new TemplateIssue("RimCord_Template_StrayBracket"));
                            break;
                        }
                        FlushText();
                        current = stack.Pop();
                        break;
                    default:
                        text.Append(c);
                        break;
                }
            }
            FlushText();
            if (stack.Count > 0) result.Issues.Add(new TemplateIssue("RimCord_Template_UnclosedBracket"));

            lock (CacheLock)
            {
                if (Cache.Count > 128) Cache.Clear();
                Cache[template] = result;
            }
            return result;
        }

        public const int MaxNameLength = 100;

        /// <summary>
        /// Built-in names are <c>[a-z0-9_]</c>. Placeholders from other mods are <c>package.id:name</c>:
        /// the package id may also contain <c>.</c> and <c>-</c>, there is exactly one colon.
        /// </summary>
        public static bool IsValidName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength) return false;
            int colon = name.IndexOf(':');
            if (colon < 0) return name.Length <= 40 && AllIn(name, 0, name.Length, false);
            if (colon == 0 || colon == name.Length - 1 || name.IndexOf(':', colon + 1) >= 0) return false;
            return AllIn(name, 0, colon, true) && name.Length - colon - 1 <= 32 && AllIn(name, colon + 1, name.Length, false);
        }

        private static bool AllIn(string s, int start, int end, bool packageChars)
        {
            for (int i = start; i < end; i++)
            {
                char c = s[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || (packageChars && (c == '.' || c == '-'));
                if (!ok) return false;
            }
            return true;
        }

        // Separators: "·", "|", "•" anywhere; "-", "–", "—", "/" only between spaces; "," followed by space.
        private static readonly Regex Separator = new Regex(@"(\s*[·|•]\s*|\s+[-–—/]\s+|\s*,\s+)", RegexOptions.CultureInvariant);
        private static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.CultureInvariant);
        private static readonly Regex EmptyParens = new Regex(@"\(\s*\)|\[\s*\]", RegexOptions.CultureInvariant);

        public static string Cleanup(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            s = EmptyParens.Replace(s, " ");
            string[] parts = Separator.Split(s);
            var sb = new StringBuilder(s.Length);
            string pendingSep = null;
            for (int i = 0; i < parts.Length; i++)
            {
                bool isSep = i % 2 == 1;
                if (isSep)
                {
                    if (sb.Length > 0 && pendingSep == null) pendingSep = NormalizeSeparator(parts[i]);
                    continue;
                }
                string segment = Spaces.Replace(parts[i], " ").Trim();
                if (segment.Length == 0) continue;
                if (sb.Length > 0) sb.Append(pendingSep ?? " ");
                sb.Append(segment);
                pendingSep = null;
            }
            return sb.ToString();
        }

        private static string NormalizeSeparator(string raw)
        {
            string core = raw.Trim();
            return core == "," ? ", " : " " + core + " ";
        }
    }
}
