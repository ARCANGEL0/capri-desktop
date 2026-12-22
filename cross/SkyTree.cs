using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CapriDesktop
{
    // skydive v2 - what she "sees" as text. one thing on screen she could click
    internal sealed class SkyNode
    {
        public int Id;
        public string Src = "", Kind = "", Label = "", Row = "", Code = "", Key = "", Surface = "";
        public bool? Selected;
        public ComputerRect Box;
        public ScanTag Tag;

        public (int X, int Y) mid() => (Box.X + Box.Width / 2, Box.Y + Box.Height / 2);
    }

    // a whole look at the desktop, no pixels
    internal sealed class SkyView
    {
        public List<SkyNode> Nodes = new List<SkyNode>();
        public List<string> Layers = new List<string>();
        public Dictionary<string, ComputerRect> Boxes = new Dictionary<string, ComputerRect>();
        public string Lang = "", App = "", Title = "";
        public ComputerSnapshot Snap;
        public int Ws;
        public ComputerRect Screen;
        public bool AppTreeTried;

        // fix #13: the layer hangs around while the close anim plays, so Esc looked like it failed and the toggle re-opened it.
        // trust the shell's own open flag when we got a tree, layers only as a fallback
        public HashSet<string> ShellOpen;
        public bool modalOpen(string name) => ShellOpen != null ? ShellOpen.Contains(name) : Layers.Contains("modal_" + name);
        public IEnumerable<string> modals() => ShellOpen ?? (IEnumerable<string>)Layers.Where(l => l.StartsWith("modal_", StringComparison.Ordinal)).Select(l => l.Substring(6));

        // cheap fingerprint so scrolling knows when nothing moves anymore
        // fix #6: toggles all say "ON" in the same spots, only the row titles move. sig w/o rows thought the list was stuck
        public string sig() => string.Join("|", Nodes.Select(n => n.Label + "/" + n.Row + "/" + n.Code + "@" + n.Box.X + "," + n.Box.Y));
    }

    internal static class SkyTree
    {
        static readonly Regex Arrows = new Regex(@"[▾▴▸◂▲▼►◄…]+");

        // hyprctl layers -j -> namespace => box. first one wins if a monitor repeats it
        internal static Dictionary<string, ComputerRect> layerBoxes(string json)
        {
            var boxes = new Dictionary<string, ComputerRect>(StringComparer.Ordinal);
            if (string.IsNullOrWhiteSpace(json)) return boxes;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(json);
                foreach (JsonProperty mon in doc.RootElement.EnumerateObject())
                {
                    if (!mon.Value.TryGetProperty("levels", out JsonElement levels)) continue;
                    foreach (JsonProperty lv in levels.EnumerateObject())
                        foreach (JsonElement l in lv.Value.EnumerateArray())
                        {
                            string ns = l.TryGetProperty("namespace", out JsonElement n) ? n.GetString() ?? "" : "";
                            if (ns.Length == 0 || boxes.ContainsKey(ns)) continue;
                            boxes[ns] = new ComputerRect(num(l, "x"), num(l, "y"), num(l, "w"), num(l, "h"));
                        }
                }
            }
            catch (JsonException) { }
            return boxes;
        }

        static int num(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? (int)Math.Round(v.GetDouble()) : 0;
        static string str(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        // cyberarch uitree -> nodes in screen px. modal boxes are plane px, layer tells where + how big
        internal static string readShell(string json, Dictionary<string, ComputerRect> layers, List<SkyNode> into, HashSet<string> open = null)
        {
            if (string.IsNullOrWhiteSpace(json) || !json.TrimStart().StartsWith("{", StringComparison.Ordinal)) return "";
            string lang = "";
            try
            {
                using JsonDocument doc = JsonDocument.Parse(json);
                lang = str(doc.RootElement, "lang");
                if (!doc.RootElement.TryGetProperty("modals", out JsonElement modals)) return lang;
                foreach (JsonElement m in modals.EnumerateArray())
                {
                    string name = str(m, "name");
                    if (!(m.TryGetProperty("open", out JsonElement o) && o.ValueKind == JsonValueKind.True)) continue;
                    open?.Add(name);
                    if (!layers.TryGetValue("modal_" + name, out ComputerRect at) || at.Width <= 0) continue;
                    double pw = m.TryGetProperty("w", out JsonElement w) ? w.GetDouble() : at.Width;
                    double ph = m.TryGetProperty("h", out JsonElement h) ? h.GetDouble() : at.Height;
                    double sx = at.Width / Math.Max(1, pw), sy = at.Height / Math.Max(1, ph);
                    if (!m.TryGetProperty("regions", out JsonElement regions)) continue;
                    foreach (JsonElement r in regions.EnumerateArray())
                    {
                        var box = new ComputerRect(at.X + (int)Math.Round(num(r, "x") * sx), at.Y + (int)Math.Round(num(r, "y") * sy),
                            (int)Math.Round(num(r, "w") * sx), (int)Math.Round(num(r, "h") * sy));
                        if (box.Width < 3 || box.Height < 3) continue;
                        bool? picked = r.TryGetProperty("selected", out JsonElement s) && (s.ValueKind == JsonValueKind.True || s.ValueKind == JsonValueKind.False) ? s.GetBoolean() : (bool?)null;
                        into.Add(new SkyNode
                        {
                            Src = "shell", Surface = name, Kind = str(r, "kind"), Label = clean(str(r, "label")), Row = clean(str(r, "row")),
                            Code = str(r, "code"), Key = str(r, "key"), Selected = picked, Box = box,
                        });
                    }
                }
            }
            catch (JsonException) { }
            return lang;
        }

        // at-spi tags from Scanner -> nodes. already screen px
        internal static void readApp(List<ScanTag> tags, string app, List<SkyNode> into)
        {
            if (tags == null) return;
            foreach (ScanTag t in tags.OrderByDescending(t => t.Score).Take(70))
                into.Add(new SkyNode
                {
                    Src = "app", Surface = app ?? "", Kind = (t.Kind ?? "").Split(',')[0], Label = clean(t.Name), Row = clean(t.Does),
                    Selected = (t.Kind ?? "").Contains(", on") || (t.Kind ?? "").Contains("picked") ? true : (t.Kind ?? "").Contains(", off") ? false : (bool?)null,
                    Box = new ComputerRect(t.Box.X, t.Box.Y, t.Box.Width, t.Box.Height), Tag = t,
                });
        }

        internal static string clean(string s) => Arrows.Replace(s ?? "", "").Trim();

        internal static void number(SkyView v) { for (int i = 0; i < v.Nodes.Count; i++) v.Nodes[i].Id = i + 1; }

        // the bit the model reads. kept short on purpose, every char is a token
        internal static string flatten(SkyView v, int most = 90)
        {
            var sb = new StringBuilder();
            sb.Append("workspace ").Append(v.Ws).Append(", focused app ").Append(v.App.Length == 0 ? "none" : v.App);
            if (v.Title.Length > 0) sb.Append(" \"").Append(cut(v.Title, 60)).Append('"');
            sb.Append(", shell language ").Append(v.Lang.Length == 0 ? "?" : v.Lang).Append('\n');
            var open = v.modals().ToList();
            sb.Append("open shell modals: ").Append(open.Count == 0 ? "none" : string.Join(", ", open)).Append('\n');
            if (v.Nodes.Count == 0) { sb.Append("no clickable things known (no tree for this app) - ask for a look if you need eyes\n"); return sb.ToString(); }
            foreach (SkyNode n in v.Nodes.Take(most))
            {
                sb.Append(n.Id).Append(' ').Append(n.Kind.Length == 0 ? "item" : n.Kind).Append(" \"").Append(cut(n.Label, 48)).Append('"');
                if (n.Row.Length > 0 && n.Row != n.Label) sb.Append(" row \"").Append(cut(n.Row, 40)).Append('"');
                if (n.Code.Length > 0) sb.Append(" code ").Append(n.Code);
                if (n.Selected == true) sb.Append(" [on]");
                sb.Append(" in ").Append(n.Src == "shell" ? n.Surface : "app");
                sb.Append(" @").Append(n.Box.X).Append(',').Append(n.Box.Y).Append(' ').Append(n.Box.Width).Append('x').Append(n.Box.Height).Append('\n');
            }
            if (v.Nodes.Count > most) sb.Append("(+").Append(v.Nodes.Count - most).Append(" more)\n");
            return sb.ToString();
        }

        static string cut(string s, int n) { s ??= ""; return s.Length <= n ? s : s.Substring(0, n) + "…"; }

        static string norm(string s) => Regex.Replace(clean(s).ToLowerInvariant().Normalize(NormalizationForm.FormD), @"\p{Mn}", "").Trim();

        // label/row/code match. exact beats contains, shell beats app cus shell is what she drives most
        internal static SkyNode find(SkyView v, string want, string surface = null)
        {
            if (v == null || string.IsNullOrWhiteSpace(want)) return null;
            string w = norm(want);
            SkyNode best = null;
            int bestScore = 0;
            foreach (SkyNode n in v.Nodes)
            {
                if (surface != null && n.Surface != surface) continue;
                int score = norm(n.Label) == w || norm(n.Row) == w || n.Code.Equals(want, StringComparison.OrdinalIgnoreCase) ? 3
                    : norm(n.Label).Contains(w) || norm(n.Row).Contains(w) ? 2 : 0;
                if (score == 0) continue;
                if (n.Src == "shell") score++;
                if (score > bestScore) { best = n; bestScore = score; }
            }
            return best;
        }

        internal static SkyNode byId(SkyView v, int id) => v?.Nodes.FirstOrDefault(n => n.Id == id);
    }
}
