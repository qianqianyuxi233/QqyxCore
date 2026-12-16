using Kingmaker.EntitySystem.Entities;
using UnityEngine;

namespace QqyxCore.UI;

/// <summary>Register on the game thread. Retain and dispose the handle to remove the page.</summary>
public static class PanelPages {
    internal sealed class Page : IDisposable {
        internal string Id, Title;
        internal int Order;
        internal Func<UnitEntityData, bool> Visible;
        internal Action<PageContext> Open;
        public void Dispose() {
            if (pages.TryGetValue(Id, out var current) && ReferenceEquals(current, this)) {
                pages.Remove(Id);
                sorted = null;
            }
        }
    }
    private static readonly Dictionary<string, Page> pages = new(StringComparer.Ordinal);
    private static Page[] sorted;

    public static IDisposable Register(string id, string title, Action<PageContext> open, int order = 200,
        Func<UnitEntityData, bool> visible = null) {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Page ID and title must be non-empty.");
        if (open == null)
            throw new ArgumentNullException(nameof(open));
        if (pages.ContainsKey(id))
            throw new ArgumentException("Duplicate page ID " + id, nameof(id));
        var page = new Page { Id = id, Title = title, Order = order, Open = open, Visible = visible };
        pages.Add(id, page);
        sorted = null;
        return page;
    }

    internal static Page[] VisibleTo(UnitEntityData unit) {
        sorted ??= pages.Values.OrderBy(p => p.Order).ThenBy(p => p.Id, StringComparer.Ordinal).ToArray();
        return sorted.Where(p => {
            try { return p.Visible?.Invoke(unit) ?? true; } catch (Exception ex) { Report(p.Id, ex); return false; }
        }).ToArray();
    }

    private static readonly HashSet<string> reported = new();
    internal static void Report(string id, Exception error) {
        if (reported.Add(id + error.Message))
            Main.Log?.Error($"[Page {id}] {error}");
    }
}

/// <summary>One mount for one unit. The host destroys Root after Closed.</summary>
public sealed class PageContext {
    public static float Width => PanelHost.Width;
    public static float Height => PanelHost.Height;
    public RectTransform Root { get; }
    public UnitEntityData Unit { get; }
    public PanelSkin Skin { get; }
    public bool IsCurrent => !closed && PanelHost.IsSelected(Unit) && Root && Root.gameObject.activeInHierarchy;
    public event Action Refresh;
    public event Action Closed;
    private bool closed;
    private readonly string id;
    internal PageContext(string id, RectTransform root, UnitEntityData unit, PanelSkin skin) {
        this.id = id;
        Root = root;
        Unit = unit;
        Skin = skin;
    }
    internal void Tick() => Refresh?.Invoke();
    internal void Close() {
        if (closed)
            return;
        closed = true;
        if (Closed != null)
            foreach (Action callback in Closed.GetInvocationList())
                try { callback(); } catch (Exception ex) { PanelPages.Report(id, ex); }
        Refresh = Closed = null;
    }

    public void Label(string text, float x, float y, float width, float height = 30, int size = 15) =>
        Skin.Text(Root, text, x, y, width, height, size, PanelSkin.White, fullLine: true);

    public void Button(string text, float x, float y, float width, float height, Action click) =>
        Skin.Button(Root, text, x, y, width, height, () => {
            if (!IsCurrent)
                return;
            try { click?.Invoke(); } catch (Exception ex) { PanelPages.Report(id, ex); }
        });
}
