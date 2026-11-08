// AoQ Mod Manager v2: VR keyboard popup (WP3, spec 3.4): QWERTY with a number row, shift (tap = next letter, tap
// again = caps lock, again = off), symbols layer, space, backspace, clear, cursor < >, OK/Cancel, preset chips,
// max length counter, validator error under the field (OK disabled while invalid), password mask.
// Layouts: Full, Name (letters, digits, space - _ .), Numeric (digits . -), Hex (0-9 A-F #).
// Names: MM_Key_<A..Z|0..9|symbol name>, MM_Key_Shift, MM_Key_Sym, MM_Key_Space, MM_Key_Back, MM_Key_Clear,
// MM_Key_Left, MM_Key_Right, MM_Key_OK, MM_Key_Cancel, MM_Preset_<text>. Physical keys are accepted on the flat screen.
using System;
using System.Collections.Generic;
using AoQModManager.Model;
using AoQModManager.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AoQModManager.UI.Popups
{
    internal sealed class KeyboardPopup : Popup
    {
        private readonly KeyboardRequest r;
        private string text;
        private int cursor;
        private int shift;          // 0 off, 1 next letter, 2 caps lock
        private bool sym;
        private TMP_Text field, error, counter;
        private Button ok, shiftBtn, symBtn;
        private RectTransform keyArea;
        private readonly List<KeyValuePair<char, Button>> charKeys = new List<KeyValuePair<char, Button>>();
        private float keysTop;
        private const float K = 36f, G = 4f, Kh = 27f;

        private static readonly string[] LetterRows = { "1234567890", "qwertyuiop", "asdfghjkl", "zxcvbnm" };
        private static readonly string[] SymbolRows = { "1234567890", "!@#$%^&*()", "-_=+[]{};:", "'\",.<>/?\\|" };
        private static readonly string[] HexRows = { "1234567890", "ABCDEF#" };
        private static readonly string[] NumericRows = { "123", "456", "789", "-0." };

        internal KeyboardPopup(KeyboardRequest req)
        {
            r = req;
            TitleText = string.IsNullOrEmpty(req.Title) ? "Enter text" : req.Title;
            text = req.Value ?? "";
            if (r.MaxLength > 0 && text.Length > r.MaxLength) text = text.Substring(0, r.MaxLength);
            cursor = text.Length;
            bool numeric = r.Layout == KeyboardLayout.Numeric;
            WinW = numeric ? 260f : 10f * K + 9f * G + 24f;
            int rows = numeric ? 4 : r.Layout == KeyboardLayout.Hex ? 2 : 4;
            float presets = HasPresets ? 26f : 0f;
            WinH = BodyTop + 30f + 15f + presets + rows * (Kh + G) + (Kh + G) + 32f + 8f;
        }

        internal override string Kind => "Keyboard";
        internal override bool EscapeCancels => false;   // handled in Frame with the other physical keys
        private bool HasPresets => r.Presets != null && r.Presets.Length > 0;

        protected override void BuildBody()
        {
            float x0 = 12f, y = BodyTop;
            var box = Theme.MakeImage(Win, "Field", x0, y, WinW - 24f, 30f, Theme.ValueBoxColor, Theme.Round);
            field = Theme.MakeText(box.transform, "Text", 6f, 0f, WinW - 36f - 44f, 30f, "", 13f, Color.white, TextAlignmentOptions.MidlineLeft);
            field.richText = false;
            field.overflowMode = TextOverflowModes.Overflow;
            counter = Theme.MakeText(box.transform, "Counter", WinW - 24f - 46f, 0f, 42f, 30f, "", 8.5f, Theme.DimText, TextAlignmentOptions.MidlineRight);
            y += 31f;
            error = Label("Error", x0, y, WinW - 24f, 14f, "", 9f, Theme.ErrorColor, TextAlignmentOptions.MidlineLeft);
            y += 15f;
            if (HasPresets)
            {
                float px = x0;
                for (int i = 0; i < r.Presets.Length && i < 8; i++)
                {
                    string p = r.Presets[i] ?? "";
                    float w = Mathf.Clamp(22f + 7.6f * p.Length, 40f, 130f);
                    if (px + w > WinW - 12f) break;
                    string val = p;
                    var chip = Btn("MM_Preset_" + Naming.Clean(p), px, y, w, 22f, p, () => SetText(val), Theme.Accent, 10f);
                    var cl = Theme.ButtonLabel(chip);
                    cl.richText = false;
                    Theme.Stretch(cl.rectTransform, 3f, 0f, 3f, 0f);
                    px += w + 4f;
                }
                y += 26f;
            }
            keysTop = y;
            keyArea = Theme.MakeRect(Win, "Keys", 0f, 0f, WinW, WinH);
            BuildKeys();
            float by = WinH - 8f - 30f;
            float bw = (WinW - 24f - G) / 2f;
            Btn("MM_Key_Cancel", x0, by, bw, 28f, "Cancel", () => Cancel(), Theme.TabColor);
            ok = Btn("MM_Key_OK", x0 + bw + G, by, bw, 28f, "OK", () => Ok(), Theme.OnColor);
            Bold(ok);
            Theme.ButtonLabel(ok).color = Color.white;
            Refresh();
        }

        private string[] Rows()
        {
            switch (r.Layout)
            {
                case KeyboardLayout.Numeric: return NumericRows;
                case KeyboardLayout.Hex: return HexRows;
                case KeyboardLayout.Name: return LetterRows;
                default: return sym ? SymbolRows : LetterRows;
            }
        }

        private void BuildKeys()
        {
            for (int i = keyArea.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(keyArea.GetChild(i).gameObject);
            charKeys.Clear();
            shiftBtn = symBtn = null;
            var rows = Rows();
            bool numeric = r.Layout == KeyboardLayout.Numeric;
            float kw = numeric ? 60f : K;
            float y = keysTop;
            for (int ri = 0; ri < rows.Length; ri++)
            {
                string row = rows[ri];
                float rowW = row.Length * kw + (row.Length - 1) * G;
                bool shiftRow = !numeric && !sym && r.Layout != KeyboardLayout.Hex && ri == 3;
                float x = (WinW - rowW) / 2f;
                if (shiftRow)
                {
                    x = 12f + 54f + G;
                    shiftBtn = Theme.MakeButton(keyArea, "MM_Key_Shift", 12f, y, 54f, Kh, "Shift", () => { shift = (shift + 1) % 3; Refresh(); }, Theme.TabColor, 10f);
                }
                foreach (char c0 in row)
                {
                    char c = c0;
                    var b = Theme.MakeButton(keyArea, "MM_Key_" + KeyName(c), x, y, kw, Kh, c.ToString(), () => Type(c), Theme.BtnColor, 13f);
                    var lbl = Theme.ButtonLabel(b);
                    lbl.richText = false;
                    charKeys.Add(new KeyValuePair<char, Button>(c, b));
                    x += kw + G;
                }
                if (shiftRow)
                    Theme.MakeButton(keyArea, "MM_Key_Back", x, y, WinW - 12f - x, Kh, "<- Back", () => Back(), Theme.TabColor, 10f);
                y += Kh + G;
            }
            // bottom row: [Sym] [Space] [<] [>] [Back] [Clear]
            float bx = 12f;
            if (r.Layout == KeyboardLayout.Full)
            {
                symBtn = Theme.MakeButton(keyArea, "MM_Key_Sym", bx, y, 54f, Kh, sym ? "abc" : "#+=", () => { sym = !sym; BuildKeys(); Refresh(); }, Theme.TabColor, 10f);
                bx += 54f + G;
                if (sym)
                    foreach (char c0 in "~`")
                    {
                        char c = c0;
                        var b = Theme.MakeButton(keyArea, "MM_Key_" + KeyName(c), bx, y, 30f, Kh, c.ToString(), () => Type(c), Theme.BtnColor, 13f);
                        Theme.ButtonLabel(b).richText = false;
                        charKeys.Add(new KeyValuePair<char, Button>(c, b));
                        bx += 30f + G;
                    }
            }
            else if (r.Layout == KeyboardLayout.Name)
            {
                foreach (char c0 in "-_.")
                {
                    char c = c0;
                    var b = Theme.MakeButton(keyArea, "MM_Key_" + KeyName(c), bx, y, 30f, Kh, c.ToString(), () => Type(c), Theme.BtnColor, 13f);
                    charKeys.Add(new KeyValuePair<char, Button>(c, b));
                    bx += 30f + G;
                }
            }
            bool space = r.Layout == KeyboardLayout.Full || r.Layout == KeyboardLayout.Name;
            float right = WinW - 12f;
            float clearW = 46f, navW = 30f;
            bool needBack = numeric || sym || r.Layout == KeyboardLayout.Hex;   // the letters layout has Back on the shift row
            float backW = needBack ? 46f : 0f;
            float spaceW = right - bx - 2f * (navW + G) - clearW - G - (needBack ? backW + G : 0f);
            if (space && spaceW > 40f)
            {
                Theme.MakeButton(keyArea, "MM_Key_Space", bx, y, spaceW, Kh, "space", () => Type(' '), Theme.BtnColor, 10f);
                bx += spaceW + G;
            }
            else bx = right - 2f * (navW + G) - clearW - (needBack ? backW + G : 0f);
            Theme.MakeButton(keyArea, "MM_Key_Left", bx, y, navW, Kh, "<", () => { cursor = Mathf.Max(0, cursor - 1); Refresh(); }, Theme.TabColor, 12f);
            bx += navW + G;
            Theme.MakeButton(keyArea, "MM_Key_Right", bx, y, navW, Kh, ">", () => { cursor = Mathf.Min(text.Length, cursor + 1); Refresh(); }, Theme.TabColor, 12f);
            bx += navW + G;
            if (needBack) { Theme.MakeButton(keyArea, "MM_Key_Back", bx, y, backW, Kh, "<- Back", () => Back(), Theme.TabColor, 9f); bx += backW + G; }
            Theme.MakeButton(keyArea, "MM_Key_Clear", bx, y, clearW, Kh, "Clear", () => SetText(""), Theme.TabColor, 10f);
            Theme.SetLayer(keyArea, Theme.Layer);
        }

        internal static string KeyName(char c)
        {
            if (c >= 'a' && c <= 'z') return char.ToUpperInvariant(c).ToString();
            if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) return c.ToString();
            switch (c)
            {
                case '-': return "Minus"; case '_': return "Underscore"; case '.': return "Dot"; case ',': return "Comma";
                case '!': return "Excl"; case '?': return "Question"; case '@': return "At"; case '#': return "Hash";
                case '$': return "Dollar"; case '%': return "Percent"; case '^': return "Caret"; case '&': return "Amp";
                case '*': return "Star"; case '(': return "LParen"; case ')': return "RParen"; case '=': return "Equals";
                case '+': return "Plus"; case '[': return "LBracket"; case ']': return "RBracket"; case '{': return "LBrace";
                case '}': return "RBrace"; case ';': return "Semicolon"; case ':': return "Colon"; case '\'': return "Quote";
                case '"': return "DQuote"; case '<': return "Lt"; case '>': return "Gt"; case '/': return "Slash";
                case '\\': return "Backslash"; case '|': return "Pipe"; case '~': return "Tilde"; case '`': return "Backtick";
                case ' ': return "Space";
                default: return "U" + ((int)c).ToString("X4");
            }
        }

        private bool Allowed(char c)
        {
            if (c < ' ' || c == 127) return false;
            switch (r.Layout)
            {
                case KeyboardLayout.Numeric: return (c >= '0' && c <= '9') || c == '.' || c == '-';
                case KeyboardLayout.Hex: return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F') || c == '#';
                case KeyboardLayout.Name: return char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_' || c == '.';
                default: return true;
            }
        }

        private void Type(char c)
        {
            if (char.IsLetter(c) && r.Layout != KeyboardLayout.Hex)
            {
                c = shift > 0 ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c);
                if (shift == 1) shift = 0;
            }
            else if (r.Layout == KeyboardLayout.Hex) c = char.ToUpperInvariant(c);
            if (!Allowed(c)) return;
            if (r.MaxLength > 0 && text.Length >= r.MaxLength) { Refresh("Max " + r.MaxLength + " characters"); return; }
            cursor = Mathf.Clamp(cursor, 0, text.Length);
            text = text.Insert(cursor, c.ToString());
            cursor++;
            Refresh();
        }

        private void Back()
        {
            cursor = Mathf.Clamp(cursor, 0, text.Length);
            if (cursor == 0) return;
            text = text.Remove(cursor - 1, 1);
            cursor--;
            Refresh();
        }

        private void SetText(string s)
        {
            s = s ?? "";
            if (r.MaxLength > 0 && s.Length > r.MaxLength) s = s.Substring(0, r.MaxLength);
            text = s;
            cursor = text.Length;
            Refresh();
        }

        private string Validation()
        {
            if (r.Validate == null) return null;
            try { return r.Validate(text); }
            catch (Exception e) { return "Validator error: " + Theme.Inner(e).Message; }
        }

        private void Refresh(string note = null)
        {
            if (field == null) return;
            string shown = r.Password ? new string('*', text.Length) : text;
            cursor = Mathf.Clamp(cursor, 0, text.Length);
            Theme.SetText(field, shown.Insert(cursor, "|"));
            Theme.SetText(counter, r.MaxLength > 0 ? text.Length + "/" + r.MaxLength : "");
            string err = Validation();
            Theme.SetText(error, err ?? note ?? "");
            Theme.SetColor(error, err != null ? Theme.ErrorColor : Theme.DimText);
            Theme.SetInteractable(ok, err == null);
            foreach (var kv in charKeys)
            {
                char c = kv.Key;
                if (!char.IsLetter(c) || r.Layout == KeyboardLayout.Hex) continue;
                Theme.SetText(Theme.ButtonLabel(kv.Value), (shift > 0 ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c)).ToString());
            }
            if (shiftBtn != null) Theme.SetColor(shiftBtn.targetGraphic, shift == 2 ? Theme.OnColor : shift == 1 ? Theme.Accent : Theme.TabColor);
        }

        private void Ok()
        {
            if (Validation() != null) { Refresh(); return; }
            string v = text;
            Plugin.Log.LogInfo("[keyboard] " + Theme.StripTags(TitleText) + " = " + (r.Password ? "(" + v.Length + " chars)" : "'" + v + "'"));
            var cb = r.Ok;
            Done("keyboard-ok", () => cb?.Invoke(v));
        }

        internal override void Cancelled() => Run("keyboard-cancel", r.Cancel);

        internal override void Frame(float now)
        {
            if (PopupHost.Key(KeyCode.Escape)) { Cancel(); return; }
            if (PopupHost.Key(KeyCode.LeftArrow)) { cursor = Mathf.Max(0, cursor - 1); Refresh(); }
            if (PopupHost.Key(KeyCode.RightArrow)) { cursor = Mathf.Min(text.Length, cursor + 1); Refresh(); }
            if (PopupHost.Key(KeyCode.Delete) && cursor < text.Length) { text = text.Remove(cursor, 1); Refresh(); }
            string s;
            try { s = Input.inputString; } catch { s = null; }
            if (string.IsNullOrEmpty(s)) s = PolledKeys();
            if (string.IsNullOrEmpty(s)) return;
            foreach (char c in s)
            {
                if (c == '\b') Back();
                else if (c == '\n' || c == '\r') { Ok(); return; }
                else
                {
                    int saved = shift;
                    shift = 0;   // physical keys bring their own case
                    char ch = c;
                    if (r.Layout == KeyboardLayout.Hex) ch = char.ToUpperInvariant(c);
                    if (Allowed(ch))
                    {
                        if (r.MaxLength > 0 && text.Length >= r.MaxLength) { shift = saved; Refresh("Max " + r.MaxLength + " characters"); continue; }
                        cursor = Mathf.Clamp(cursor, 0, text.Length);
                        text = text.Insert(cursor, ch.ToString());
                        cursor++;
                    }
                    shift = saved;
                    Refresh();
                }
            }
        }

        /// Fallback when Input.inputString is empty this frame (some Wine/Proton and overlay setups deliver key events
        /// but no text; the harness injects GetKeyDown only): letters, digits, space, - _ . , backspace, Enter.
        /// A real key press normally fills inputString in the same frame, so nothing is typed twice.
        private static string PolledKeys()
        {
            try
            {
                if (!Input.anyKeyDown) return null;
                bool sh = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                var sb = new System.Text.StringBuilder();
                for (var k = KeyCode.A; k <= KeyCode.Z; k++)
                    if (Input.GetKeyDown(k)) sb.Append(sh ? (char)('A' + (k - KeyCode.A)) : (char)('a' + (k - KeyCode.A)));
                for (int i = 0; i <= 9; i++)
                    if (Input.GetKeyDown(KeyCode.Alpha0 + i) || Input.GetKeyDown(KeyCode.Keypad0 + i)) sb.Append((char)('0' + i));
                if (Input.GetKeyDown(KeyCode.Space)) sb.Append(' ');
                if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) sb.Append(sh ? '_' : '-');
                if (Input.GetKeyDown(KeyCode.Period) || Input.GetKeyDown(KeyCode.KeypadPeriod)) sb.Append('.');
                if (Input.GetKeyDown(KeyCode.Backspace)) sb.Append('\b');
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) sb.Append('\n');
                return sb.ToString();
            }
            catch { return null; }
        }

        internal override string State() => "text='" + (r.Password ? new string('*', text.Length) : text) + "' cursor=" + cursor + " shift=" + shift
            + " sym=" + (sym ? 1 : 0) + " ok=" + (ok != null && ok.interactable ? 1 : 0) + " error='" + (error != null ? error.text : "") + "'";
    }
}
