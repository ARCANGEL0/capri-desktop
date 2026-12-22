using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CapriDesktop
{
    // the shell's live handbook (socket "handbook"): keybinds, labels in the current language, languages
    internal sealed class SkyBook
    {
        public Dictionary<string, string> Keys = new Dictionary<string, string>(StringComparer.Ordinal);
        public Dictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.Ordinal);
        public List<(string Code, string Label)> Langs = new List<(string, string)>();

        static readonly Dictionary<string, string> ModalIds = new Dictionary<string, string>
        {
            ["themesettings"] = "cfg.keyhelp.theme_settings", ["wifi"] = "cfg.keyhelp.networks", ["bt"] = "cfg.keyhelp.bluetooth",
            ["vol"] = "cfg.keyhelp.volume", ["brt"] = "cfg.keyhelp.brightness", ["pwr"] = "cfg.keyhelp.power_menu", ["bat"] = "cfg.keyhelp.battery",
            ["sys"] = "cfg.keyhelp.cpu_ram", ["aur"] = "cfg.keyhelp.system_upgrade", ["termtheme"] = "cfg.keyhelp.terminal_theme", ["update"] = "cfg.keyhelp.cyberarch_update",
        };

        // names ppl actually say -> code. the shell list only has native names (PORTUGUÊS), not "portuguese"/"inglês"
        static readonly Dictionary<string, string> Spoken = new Dictionary<string, string>
        {
            ["english"] = "en", ["ingles"] = "en", ["inglés"] = "en", ["portuguese"] = "pt", ["portugues"] = "pt", ["spanish"] = "es", ["espanhol"] = "es", ["espanol"] = "es",
            ["french"] = "fr", ["frances"] = "fr", ["german"] = "de", ["alemao"] = "de", ["deutsch"] = "de", ["italian"] = "it", ["italiano"] = "it", ["russian"] = "ru", ["russo"] = "ru",
            ["japanese"] = "ja", ["japones"] = "ja", ["chinese"] = "zh", ["chines"] = "zh", ["korean"] = "ko", ["coreano"] = "ko", ["dutch"] = "nl", ["holandes"] = "nl",
            ["polish"] = "pl", ["polones"] = "pl", ["turkish"] = "tr", ["turco"] = "tr", ["ukrainian"] = "uk", ["ucraniano"] = "uk", ["arabic"] = "ar", ["arabe"] = "ar",
            ["swedish"] = "sv", ["sueco"] = "sv", ["czech"] = "cz", ["tcheco"] = "cz", ["greek"] = "el", ["grego"] = "el", ["hebrew"] = "he", ["hebraico"] = "he",
        };

        internal static SkyBook read(string json)
        {
            var b = new SkyBook();
            if (string.IsNullOrWhiteSpace(json) || !json.TrimStart().StartsWith("{", StringComparison.Ordinal)) return b;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(json);
                JsonElement root = doc.RootElement;
                if (root.TryGetProperty("keys", out JsonElement keys))
                    foreach (JsonElement k in keys.EnumerateArray())
                    {
                        string id = k.TryGetProperty("id", out JsonElement i) ? i.GetString() ?? "" : "";
                        string chord = k.TryGetProperty("keys", out JsonElement c) ? c.GetString() ?? "" : "";
                        if (id.Length > 0 && chord.Length > 0 && !b.Keys.ContainsKey(id)) b.Keys[id] = chord.Replace(" ", "");
                    }
                if (root.TryGetProperty("labels", out JsonElement labels))
                    foreach (JsonProperty p in labels.EnumerateObject()) b.Labels[p.Name] = p.Value.GetString() ?? "";
                if (root.TryGetProperty("languages", out JsonElement langs))
                    foreach (JsonElement l in langs.EnumerateArray())
                        b.Langs.Add((l.GetProperty("code").GetString() ?? "", l.GetProperty("label").GetString() ?? ""));
            }
            catch (Exception e) when (e is JsonException || e is InvalidOperationException || e is KeyNotFoundException) { }
            return b;
        }

        // "SUPER+SHIFT+BACKSPACE" or null when the bind isn't there (rebound/claimed) -> caller uses the socket
        internal string chordFor(string modal)
        {
            if (!ModalIds.TryGetValue(modal ?? "", out string id) || !Keys.TryGetValue(id, out string chord)) return null;
            if (chord.Contains('/') || chord.Contains('…')) return null;
            return chord.ToUpperInvariant();
        }

        internal string langCode(string said)
        {
            string w = flat(said);
            if (w.Length == 0) return null;
            foreach (var (code, label) in Langs) if (flat(code) == w || flat(label) == w) return code;
            if (Spoken.TryGetValue(w, out string c)) return c;
            foreach (var (code, label) in Langs) if (flat(label).StartsWith(w, StringComparison.Ordinal) && w.Length >= 4) return code;
            return null;
        }

        internal static string flat(string s) => Regex.Replace((s ?? "").Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD), @"\p{Mn}", "");
    }

    internal static class SkyMoves
    {
        // fast path. exact asks run w/ zero model calls (stole the idea from freefall/opensky's local grammar)
        static readonly Regex Change = new Regex(@"(?i)\b(change|switch|set|put|make|muda|mude|mudar|troca|troque|trocar|altera|altere|alterar|p[oõ]e|coloca|deixa)\b");
        static readonly Regex Lang = new Regex(@"(?i)\b(language|idioma|l[ií]ngua)\b.*?\b(to|para|pra|em|in)\s+(o\s+|a\s+)?(?<lang>[\p{L}]{2,})");
        static readonly Regex Theme = new Regex(@"(?i)\b(theme|tema|palette|paleta|color scheme|esquema de cores)\b.*?\b(to|para|pra)\s+(o\s+|a\s+|the\s+)?[""'‘’“”]?(?<name>[\p{L}\p{N}][\p{L}\p{N} _-]*?)[""'‘’“”]?\s*(?:,|\.|!|\?|$|\b(por favor|please|pls|agora|now)\b)");
        static readonly Regex OpenOnWs = new Regex(@"(?i)\b(open|launch|start|abre|abra|abrir|inicia)\s+(o\s+|a\s+|the\s+|my\s+|meu\s+|minha\s+)?(?<app>[\p{L}\p{N} .+_-]+?)\s+(on|in|no|na|em)\s+(the\s+|o\s+|a\s+)?(workspace|área de trabalho|area de trabalho|ws|desktop)\s*(?<ws>\d{1,2})\b");
        static readonly Regex GoWs = new Regex(@"(?i)\b(go to|switch to|vai para|v[aá] pra|vai pra|muda para|mude para|troca para)\s+(the\s+|o\s+|a\s+)?(workspace|área de trabalho|area de trabalho|ws)\s*(?<ws>\d{1,2})\b");

        internal static List<(string Skill, string Arg)> tryFast(string asked, SkyBook book)
        {
            var moves = new List<(string, string)>();
            if (string.IsNullOrWhiteSpace(asked)) return moves;
            Match m = Lang.Match(asked);
            if (m.Success && Change.IsMatch(asked))
            {
                string code = book.langCode(m.Groups["lang"].Value);
                if (code != null) { moves.Add(("cyberLang", code)); return moves; }
            }
            m = Theme.Match(asked);
            if (m.Success && Change.IsMatch(asked) && !Lang.IsMatch(asked)) { moves.Add(("cyberTheme", m.Groups["name"].Value.Trim())); return moves; }
            m = OpenOnWs.Match(asked);
            if (m.Success) { moves.Add(("goWs", m.Groups["ws"].Value)); moves.Add(("openApp", m.Groups["app"].Value.Trim())); return moves; }
            m = GoWs.Match(asked);
            if (m.Success && asked.Length < 60) moves.Add(("goWs", m.Groups["ws"].Value));
            return moves;
        }
    }
}
