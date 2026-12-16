using HarmonyLib;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.GameModes;
using Kingmaker.UI.MVVM._PCView.InGame;
using QqyxCore.Reactions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Page = QqyxCore.UI.PanelPages.Page;

namespace QqyxCore.UI;

internal sealed partial class PanelHost : MonoBehaviour {
    internal const float Width = 716, Height = 528, ScrollW = Width - 28, CardW = ScrollW - 22;
    private const float BadgeW = 368, BadgeH = 48, Padding = 16, WindowHeight = Height + 50;
    private const string PositionX = "Qqyx.Psion.Native.X", PositionY = "Qqyx.Psion.Native.Y";
    private const string PanelX = "Qqyx.Psion.Native.PanelX", PanelY = "Qqyx.Psion.Native.PanelY";
    private const int TabsPerRow = 4;
    private static PanelHost instance;
    private InGamePCView view;
    private RectTransform root, badge, panel, navigation, dragWindow;
    private CanvasGroup presentation;
    private GraphicRaycaster raycaster;
    private PanelSkin skin;
    private TextMeshProUGUI summary, actor;
    private UnitEntityData unit;
    private Vector2 normalized, panelPosition, dragPress, dragStart;
    private bool hasPanelPosition, expanded;
    private int badgeDragReleaseFrame = -1;
    private float nextTick;
    private Page[] pages = Array.Empty<Page>();
    private Page selection;
    private PageContext mounted;
    private bool failed;

    internal static void Install() {
        if (instance != null)
            return;
        var obj = new GameObject("Qqyx Core");
        DontDestroyOnLoad(obj);
        instance = obj.AddComponent<PanelHost>();
    }

    private void Awake() {
        normalized = new Vector2(PlayerPrefs.GetFloat(PositionX, .5f), PlayerPrefs.GetFloat(PositionY, 0));
        hasPanelPosition = PlayerPrefs.HasKey(PanelX) && PlayerPrefs.HasKey(PanelY);
        panelPosition = new Vector2(PlayerPrefs.GetFloat(PanelX, .5f), PlayerPrefs.GetFloat(PanelY, 0));
    }

    private static bool InPlay(Game game) => game?.Player != null && game.CurrentlyLoadedArea != null &&
        !game.IsLoadingSave && game.IsControllerMouse && (game.CurrentMode == GameModeType.Default || game.CurrentMode == GameModeType.Pause);
    private static UnitEntityData Selected(Game game) {
        var u = game.SelectionCharacter?.FirstSelectedUnit;
        return u != null && u.IsInGame && u.IsDirectlyControllable && game.Player.PartyAndPets.Contains(u) ? u : null;
    }
    internal static bool IsSelected(UnitEntityData u) => InPlay(Game.Instance) && ReferenceEquals(u, Selected(Game.Instance));

    private void Hide() {
        ClosePage();
        if (root && root.gameObject.activeSelf)
            root.gameObject.SetActive(false);
        ClearCapture();
        nextTick = 0;
    }

    private void Update() {
        var game = Game.Instance;
        bool play = InPlay(game);
        var selected = play ? Selected(game) : null;
        if (!ReferenceEquals(selected, unit)) {
            Hide();
            unit = selected;
        }
        if (!Main.Ready || !IndependentUiPreferences.Visible || unit == null ||
            ReactionHud.HasExecutionWindow || Legacy.DetailVisible) {
            Hide();
            return;
        }
        if (Time.unscaledTime < nextTick)
            return;
        nextTick = Time.unscaledTime + .15f;
        if (!view || !view.isActiveAndEnabled)
            view = FindObjectOfType<InGamePCView>();
        if (!view || !view.isActiveAndEnabled) { Hide(); nextTick = Time.unscaledTime + .15f; return; }
        ReactionHud.Attach(view);
        if (!root)
            Mount();
        IndependentUiPreferences.ApplyOpacity(presentation);
        var visible = PanelPages.VisibleTo(unit);
        if (!pages.SequenceEqual(visible)) {
            pages = visible;
            Select(pages.Contains(selection) ? selection : pages.FirstOrDefault());
        }
        if (selection == null) { Hide(); return; }
        root.gameObject.SetActive(true);
        RefreshPanel();
    }

    private void Mount() {
        var host = new GameObject("Qqyx Core Canvas", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster));
        DontDestroyOnLoad(host);
        root = (RectTransform)host.transform;
        var canvas = host.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;
        var scaler = host.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = .5f;
        raycaster = host.GetComponent<GraphicRaycaster>();
        presentation = host.AddComponent<CanvasGroup>();
        var fonts = view.GetComponentsInChildren<TMP_Text>(true).Select(t => t.font).Where(f => f != null).Distinct().ToArray();
        skin = new PanelSkin(fonts.FirstOrDefault(f => f.HasCharacter('芊', true)) ??
            fonts.FirstOrDefault() ?? TMP_Settings.defaultFontAsset);

        badge = PanelSkin.Frame(root, "Core Entry", 0, 0, BadgeW, BadgeH, PanelSkin.Obsidian, PanelSkin.Copper, true);
        PanelSkin.TopSheen(badge, 2, 2, BadgeW - 4, 18);
        var grip = PanelSkin.Box(badge, "Drag", 4, 5, 22, BadgeH - 10);
        PanelSkin.PaintRounded(grip, PanelSkin.Deep, true);
        PanelSkin.GripDots(grip, 7, 13, 3, PanelSkin.Copper);
        AddDragTarget(grip, badge);
        var open = skin.Button(badge, "", 28, 3, BadgeW - 31, BadgeH - 6, () => {
            if (dragWindow != badge && badgeDragReleaseFrame != Time.frameCount)
                Toggle();
        }, Color.clear, borderColor: Color.clear);
        AddDragTarget((RectTransform)open.transform, badge);
        skin.Text(open.transform, "芊芊羽兮核心", 8, 0, 108, 42, 16, PanelSkin.Gold, true, fullLine: true);
        summary = skin.Text(open.transform, "", 120, 0, 206, 42, 13, PanelSkin.Violet, true,
            TextAlignmentOptions.MidlineRight, fullLine: true);

        panel = PanelSkin.Frame(root, "Core Panel", 0, 0, Width, WindowHeight, PanelSkin.Ink, PanelSkin.Copper, true);
        PanelSkin.Plate(panel, "Header", 2, 2, Width - 4, 48, PanelSkin.Obsidian);
        PanelSkin.TopSheen(panel, 2, 2, Width - 4, 24);
        PanelSkin.Plate(panel, "Rule", 2, 49, Width - 4, 1, PanelSkin.Copper);
        var drag = PanelSkin.Box(panel, "Drag", 4, 4, Width - 52, 42);
        PanelSkin.Paint(drag, new Color(1, 1, 1, .01f), true);
        AddDragTarget(drag, panel);
        PanelSkin.GripDots(panel, 12, 18, 3, PanelSkin.Copper);
        actor = skin.Text(panel, "", 30, 10, 132, 30, 15, PanelSkin.Gold, true, fullLine: true);
        skin.Button(panel, "×", Width - 42, 10, 30, 30, Toggle, PanelSkin.Card, 17, PanelSkin.CopperSoft);
        panel.gameObject.SetActive(expanded);
    }

    private static void Drop(RectTransform node) {
        if (!node)
            return;
        node.gameObject.SetActive(false);
        Destroy(node.gameObject);
    }

    private void ClosePage() {
        if (mounted != null) {
            mounted.Close();
            Drop(mounted.Root);
            mounted = null;
        }
        failed = false;
    }

    private void Select(Page page) {
        ClosePage();
        selection = page;
        Drop(navigation);
        if (page == null)
            return;
        navigation = PanelSkin.Box(panel, "Pages", 168, 0, 500, 50);
        int start = (Array.IndexOf(pages, page) / TabsPerRow) * TabsPerRow;
        void Jump(int index) { Select(pages[index]); RefreshPanel(); }
        if (pages.Length > TabsPerRow) {
            skin.Button(navigation, "‹", 0, 9, 30, 32, () => Jump(start - 1)).interactable = start > 0;
            skin.Button(navigation, "›", 466, 9, 30, 32, () => Jump(start + TabsPerRow)).interactable = start + TabsPerRow < pages.Length;
        }
        int x = 36;
        foreach (var p in pages.Skip(start).Take(TabsPerRow)) {
            bool on = p == page;
            var tab = skin.Button(navigation, p.Title, x, 9, 102, 32, () => {
                if (p != selection) { Select(p); RefreshPanel(); }
            }, on ? PanelSkin.ButtonActive : PanelSkin.Deep, 14, on ? PanelSkin.Copper : PanelSkin.Stroke, pill: true);
            var caption = tab.GetComponentInChildren<TMP_Text>(true);
            if (caption != null)
                caption.overflowMode = TextOverflowModes.Ellipsis;
            if (on)
                PanelSkin.Plate(navigation, "Current", x + 22, 47, 58, 2, PanelSkin.Gold);
            x += 107;
        }
    }

    private void Toggle() {
        expanded = !expanded;
        if (!expanded)
            ClosePage();
        RefreshPanel();
    }

    private void RefreshPanel() {
        if (unit == null || !IsSelected(unit))
            return;
        Layout();
        actor.text = unit.CharacterName;
        summary.text = (Legacy.Status(unit) ?? unit.CharacterName + " · " + selection.Title) + (expanded ? "  ▴" : "  ▾");
        panel.gameObject.SetActive(expanded);
        if (!expanded || failed)
            return;
        try {
            if (mounted == null) {
                var node = PanelSkin.Box(panel, selection.Id, 0, 50, Width, Height);
                mounted = new PageContext(selection.Id, node, unit, skin);
                selection.Open(mounted);
            }
            mounted.Tick();
        } catch (Exception ex) {
            PanelPages.Report(selection.Id, ex);
            ClosePage();
            failed = true;
            mounted = new PageContext(selection.Id, PanelSkin.Box(panel, "Error", 0, 50, Width, Height), unit, skin);
            mounted.Label("此页面加载失败，请查看模组日志。可切换到其他页面。", 24, 28, 650);
        }
    }

    [HarmonyPatch(typeof(InGamePCView), "BindViewImplementation")]
    private static class Binding {
        private static void Postfix(InGamePCView __instance) {
            if (instance) { instance.view = __instance; instance.nextTick = 0; }
        }
    }
}
