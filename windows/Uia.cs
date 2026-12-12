using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Automation;
using static KiwiRemote.Native;

namespace KiwiRemote
{
    /// <summary>Lê os botões, campos e textos da janela em foco (UI Automation), para achar coisas pelo texto.</summary>
    internal static class Uia
    {
        public struct Hit
        {
            public string Name, Type;
            public Rectangle Bounds;
            public Point Center => new Point(Bounds.Left + Bounds.Width / 2, Bounds.Top + Bounds.Height / 2);
        }

        /// <summary>Elementos visíveis com nome na janela em foco (limite de nós e de tempo).</summary>
        public static List<Hit> Elements(int maxMs = 2500, int maxNodes = 1500)
        {
            var list = new List<Hit>();
            try
            {
                var fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return list;
                uint pid; GetWindowThreadProcessId(fg, out pid);
                if (pid == (uint)Process.GetCurrentProcess().Id) return list;
                var root = AutomationElement.FromHandle(fg);
                var walker = TreeWalker.ControlViewWalker;
                var sw = Stopwatch.StartNew();
                int nodes = 0;
                var stack = new Stack<AutomationElement>();
                stack.Push(root);
                while (stack.Count > 0 && nodes < maxNodes && sw.ElapsedMilliseconds < maxMs)
                {
                    var e = stack.Pop(); nodes++;
                    try
                    {
                        var cur = e.Current;
                        if (!cur.IsOffscreen)
                        {
                            var r = cur.BoundingRectangle;
                            var name = (cur.Name ?? "").Trim();
                            if (name.Length > 0 && !r.IsEmpty && r.Width >= 2 && r.Height >= 2 && e != root)
                            {
                                if (name.Length > 80) name = name.Substring(0, 80) + "…";
                                list.Add(new Hit
                                {
                                    Name = name,
                                    Type = (cur.ControlType?.ProgrammaticName ?? "").Replace("ControlType.", ""),
                                    Bounds = new Rectangle((int)r.Left, (int)r.Top, (int)r.Width, (int)r.Height),
                                });
                            }
                        }
                        // filhos na ordem (pilha ao contrário)
                        var kids = new List<AutomationElement>();
                        var c = walker.GetFirstChild(e);
                        while (c != null && kids.Count < 300) { kids.Add(c); c = walker.GetNextSibling(c); }
                        for (int i = kids.Count - 1; i >= 0; i--) stack.Push(kids[i]);
                    }
                    catch { }
                }
            }
            catch { }
            return list;
        }

        static readonly HashSet<string> Clickable = new HashSet<string> { "Button", "MenuItem", "Hyperlink", "ListItem", "TabItem", "CheckBox", "RadioButton", "TreeItem", "ComboBox", "Edit", "SplitButton" };

        /// <summary>Acha o elemento cujo nome contém o texto. Prefere nome igual e coisas clicáveis.</summary>
        public static Hit? Find(string text, int maxMs = 2500)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return null;
            var all = Elements(maxMs).Where(h => h.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (all.Count == 0) return null;
            return all.OrderBy(h => string.Equals(h.Name, text, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                      .ThenBy(h => Clickable.Contains(h.Type) ? 0 : 1)
                      .ThenBy(h => h.Name.Length)
                      .First();
        }

        /// <summary>Texto para o get_ui: elementos da janela em foco, em coordenadas do screenshot.</summary>
        public static string Describe(Func<Rectangle, Rectangle> toImg)
        {
            var els = Elements();
            if (els.Count == 0) return "";
            var lines = els.Take(80).Select(h =>
            {
                var b = toImg(h.Bounds);
                return $"- {h.Type} \"{h.Name}\" center {b.Left + b.Width / 2},{b.Top + b.Height / 2}";
            });
            return "\n\nNa janela em foco (tap com text também funciona):\n" + string.Join("\n", lines) + (els.Count > 80 ? $"\n(+{els.Count - 80} outros)" : "");
        }
    }
}
