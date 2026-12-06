using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RimCord.Core
{
    public static class TextLimits
    {
        public const int MaxText = 128;        // details, state, image tooltips
        public const int MaxButtonLabel = 32;
        public const int MaxUrl = 512;
        public const int MaxAssetKey = 256;

        private static readonly Regex RichTextTag = new Regex(@"</?(color|b|i|size)(=[^>]*)?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Whitespace = new Regex(@"\s+", RegexOptions.CultureInvariant);

        public static string Clean(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            string s = RichTextTag.Replace(value, string.Empty);
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
                sb.Append(char.IsControl(c) ? ' ' : c);
            return Whitespace.Replace(sb.ToString(), " ").Trim();
        }

        /// <summary>
        /// Fits text into <paramref name="maxLength"/> UTF-16 code units without splitting
        /// surrogate pairs or combining sequences. Truncated text ends with an ellipsis.
        /// </summary>
        public static string Truncate(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value) || maxLength <= 0) return string.Empty;
            if (value.Length <= maxLength) return value;
            int budget = maxLength - 1; // room for '…'
            int[] starts = StringInfo.ParseCombiningCharacters(value);
            int end = 0;
            for (int k = 0; k < starts.Length; k++)
            {
                int elementEnd = k + 1 < starts.Length ? starts[k + 1] : value.Length;
                if (elementEnd > budget) break;
                end = elementEnd;
            }
            return value.Substring(0, end).TrimEnd() + "…";
        }

        /// <summary>Clean + truncate. Returns null when nothing usable remains. Discord rejects 1-char fields, so those are padded.</summary>
        public static string ForDiscord(string value, int maxLength = MaxText)
        {
            string s = Truncate(Clean(value), maxLength);
            if (s.Length == 0) return null;
            if (s.Length == 1) s += "​";
            return s;
        }

        public static bool IsValidButtonUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url) || url.Length > MaxUrl) return false;
            return Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
                && !string.IsNullOrEmpty(uri.Host);
        }

        public static bool IsValidImage(string keyOrUrl)
        {
            if (string.IsNullOrWhiteSpace(keyOrUrl)) return false;
            if (keyOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return keyOrUrl.Length <= MaxUrl && Uri.TryCreate(keyOrUrl, UriKind.Absolute, out _);
            if (keyOrUrl.Length > MaxAssetKey) return false;
            foreach (char c in keyOrUrl)
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-')) return false;
            return true;
        }
    }

    public sealed class PresenceButton : IEquatable<PresenceButton>
    {
        public PresenceButton(string label, string url) { Label = label; Url = url; }
        public string Label { get; }
        public string Url { get; }
        public bool Equals(PresenceButton other) => other != null && Label == other.Label && Url == other.Url;
        public override bool Equals(object obj) => Equals(obj as PresenceButton);
        public override int GetHashCode() => ((Label ?? "").GetHashCode() * 397) ^ (Url ?? "").GetHashCode();
    }

    public sealed class PresenceSnapshot : IEquatable<PresenceSnapshot>
    {
        public string Details { get; set; }
        public string State { get; set; }
        public string LargeImage { get; set; }
        public string LargeText { get; set; }
        public string SmallImage { get; set; }
        public string SmallText { get; set; }
        public long? StartUnix { get; set; }
        public long? EndUnix { get; set; }
        public int? PartySize { get; set; }
        public int? PartyMax { get; set; }
        public string PartyId { get; set; }
        public IReadOnlyList<PresenceButton> Buttons { get; set; } = Array.Empty<PresenceButton>();

        public PresenceSnapshot Normalized()
        {
            var n = new PresenceSnapshot
            {
                Details = TextLimits.ForDiscord(Details),
                State = TextLimits.ForDiscord(State),
                LargeImage = TextLimits.IsValidImage(LargeImage) ? LargeImage : null,
                SmallImage = TextLimits.IsValidImage(SmallImage) ? SmallImage : null,
                StartUnix = StartUnix > 0 ? StartUnix : null,
                EndUnix = EndUnix > 0 ? EndUnix : null,
            };
            n.LargeText = n.LargeImage != null ? TextLimits.ForDiscord(LargeText) : null;
            n.SmallText = n.SmallImage != null ? TextLimits.ForDiscord(SmallText) : null;
            if (PartySize.HasValue && PartySize.Value > 0)
            {
                n.PartySize = PartySize.Value;
                n.PartyMax = Math.Max(PartyMax ?? PartySize.Value, PartySize.Value);
                n.PartyId = string.IsNullOrEmpty(PartyId) ? "rimcord_colony" : PartyId;
            }
            var buttons = new List<PresenceButton>(2);
            if (Buttons != null)
            {
                foreach (var b in Buttons)
                {
                    if (buttons.Count == 2) break;
                    if (b == null || !TextLimits.IsValidButtonUrl(b.Url)) continue;
                    string label = TextLimits.Truncate(TextLimits.Clean(b.Label), TextLimits.MaxButtonLabel);
                    if (label.Length == 0) continue;
                    buttons.Add(new PresenceButton(label, b.Url.Trim()));
                }
            }
            n.Buttons = buttons;
            return n;
        }

        public void WriteActivity(JsonWriter w)
        {
            w.BeginObject();
            if (Details != null) w.Prop("details", Details);
            if (State != null) w.Prop("state", State);
            if (StartUnix.HasValue || EndUnix.HasValue)
            {
                w.Name("timestamps").BeginObject();
                if (StartUnix.HasValue) w.Prop("start", StartUnix.Value);
                if (EndUnix.HasValue) w.Prop("end", EndUnix.Value);
                w.EndObject();
            }
            if (LargeImage != null || SmallImage != null)
            {
                w.Name("assets").BeginObject();
                if (LargeImage != null) w.Prop("large_image", LargeImage);
                if (LargeText != null) w.Prop("large_text", LargeText);
                if (SmallImage != null) w.Prop("small_image", SmallImage);
                if (SmallText != null) w.Prop("small_text", SmallText);
                w.EndObject();
            }
            if (PartySize.HasValue)
            {
                w.Name("party").BeginObject().Prop("id", PartyId ?? "rimcord_colony");
                w.Name("size").BeginArray().Value(PartySize.Value).Value(PartyMax ?? PartySize.Value).EndArray();
                w.EndObject();
            }
            if (Buttons != null && Buttons.Count > 0)
            {
                w.Name("buttons").BeginArray();
                foreach (var b in Buttons) w.BeginObject().Prop("label", b.Label).Prop("url", b.Url).EndObject();
                w.EndArray();
            }
            w.EndObject();
        }

        public bool Equals(PresenceSnapshot o)
        {
            if (o == null) return false;
            if (ReferenceEquals(this, o)) return true;
            if (Details != o.Details || State != o.State || LargeImage != o.LargeImage || LargeText != o.LargeText
                || SmallImage != o.SmallImage || SmallText != o.SmallText || StartUnix != o.StartUnix || EndUnix != o.EndUnix
                || PartySize != o.PartySize || PartyMax != o.PartyMax || PartyId != o.PartyId) return false;
            int a = Buttons?.Count ?? 0, b = o.Buttons?.Count ?? 0;
            if (a != b) return false;
            for (int i = 0; i < a; i++) if (!Buttons[i].Equals(o.Buttons[i])) return false;
            return true;
        }

        public override bool Equals(object obj) => Equals(obj as PresenceSnapshot);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + (Details ?? "").GetHashCode();
                h = h * 31 + (State ?? "").GetHashCode();
                h = h * 31 + (LargeImage ?? "").GetHashCode();
                h = h * 31 + StartUnix.GetHashCode();
                h = h * 31 + PartySize.GetHashCode();
                return h;
            }
        }
    }
}
