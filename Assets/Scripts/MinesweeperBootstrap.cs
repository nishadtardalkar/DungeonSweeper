using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace DungeonSweeper
{
    /// <summary>
    /// Dungeon-sweeper bootstrap. Single-file, fully code-driven so the scene
    /// can stay empty - just hit Play. The hero explores a grid, fighting
    /// monsters whose HP×DMG (per foe, summed) forms the "number" on adjacent cells. Find
    /// and slay the boss to win.
    /// </summary>
    public sealed class MinesweeperBootstrap : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoSpawn()
        {
            if (FindAnyObjectByType<MinesweeperBootstrap>() != null) return;
            var go = new GameObject("[DungeonSweeper]");
            go.AddComponent<MinesweeperBootstrap>();
        }

        // ---------------- Configuration ----------------
        private const int Width = 100;
        private const int Height = 100;
        private const float CellSize = 96f;
        private const float CellSpacing = 4f;

        // Population per board (100x100 = 10,000 cells), tuned for large-map density.
        private const int HealCells = 180;
        private const int XpCells = 180;

        // Monster tiers (Hp, Dmg, count)
        private static readonly (int hp, int dmg, int count)[] MonsterTiers =
        {
            (1, 1, 350),  // weak
            (3, 2, 250),  // medium
            (6, 3, 150)   // strong
        };

        // Boss
        private const int BossHp = 18;
        private const int BossDmg = 6;

        // Heal / XP magnitudes
        private const int HealAmount = 6;
        private const int XpFromCell = 8;

        // Hero progression
        // XpThresholds[level] = total XP required to *reach* (level + 1).
        // Level starts at 1, max level = thresholds.Length.
        private static readonly int[] XpThresholds = { 10, 25, 50, 100, 200 };
        private const int BaseMaxHp = 10;
        private const int BaseDmg = 1;
        private const int HpPerLevel = 5;
        private const int DmgPerLevel = 1;

        // ---------------- Palette ----------------
        private static readonly Color BgColor       = new Color(0.10f, 0.11f, 0.14f);
        private static readonly Color HiddenColor   = new Color(0.30f, 0.55f, 0.85f);
        private static readonly Color HiddenAlt     = new Color(0.27f, 0.50f, 0.78f);
        private static readonly Color FrontierColor = new Color(0.40f, 0.68f, 0.96f);
        private static readonly Color FrontierAlt   = new Color(0.35f, 0.61f, 0.89f);
        private static readonly Color BlockedColor  = new Color(0.19f, 0.30f, 0.44f);
        private static readonly Color BlockedAlt    = new Color(0.16f, 0.26f, 0.39f);
        private static readonly Color FloorColor    = new Color(0.85f, 0.83f, 0.78f);
        private static readonly Color FloorAlt      = new Color(0.78f, 0.76f, 0.71f);
        private static readonly Color HealTint      = new Color(0.55f, 0.85f, 0.55f);
        private static readonly Color HealTintAlt   = new Color(0.48f, 0.78f, 0.48f);
        private static readonly Color XpTint        = new Color(0.75f, 0.55f, 0.90f);
        private static readonly Color XpTintAlt     = new Color(0.68f, 0.48f, 0.83f);
        private static readonly Color BossDownTint  = new Color(0.95f, 0.80f, 0.30f);
        private static readonly Color BossDownAlt   = new Color(0.88f, 0.73f, 0.23f);
        private static readonly Color EngagedTint   = new Color(0.72f, 0.42f, 0.18f);
        private static readonly Color EngagedAlt    = new Color(0.65f, 0.36f, 0.14f);
        private static readonly Color FlagText      = new Color(0.95f, 0.85f, 0.20f);

        private static Color ThreatColor(int n)
        {
            if (n <= 0) return Color.clear;
            if (n <= 2)   return new Color(0.10f, 0.40f, 0.90f);
            if (n <= 6)   return new Color(0.10f, 0.55f, 0.20f);
            if (n <= 18)  return new Color(0.85f, 0.55f, 0.10f);
            if (n <= 60)  return new Color(0.85f, 0.30f, 0.10f);
            if (n <= 120) return new Color(0.75f, 0.10f, 0.15f);
            return new Color(0.45f, 0.05f, 0.08f);
        }

        // ---------------- Cell model ----------------
        private enum Content { Empty, Monster, Boss, Heal, Xp }

        private sealed class Cell
        {
            public int X, Y;
            public Content Content;
            public int Hp;        // monster / boss
            public int MaxHp;
            public int Dmg;
            public int Heal;      // heal cell amount
            public int Xp;        // xp cell amount
            public bool Revealed;
            public bool Flagged;
            /// <summary>Monster/boss tile has been attacked at least once and is still alive.</summary>
            public bool Engaged;
            /// <summary>Heal/XP pickup has been used.</summary>
            public bool Consumed;

            public RectTransform ViewRoot;
            public Image Background;
            public Text Label;

            public bool IsThreat =>
                (Content == Content.Monster || Content == Content.Boss) && Hp > 0;
        }

        // ---------------- State ----------------
        private Cell[,] _cells;
        private bool _gameOver;

        private int _heroLevel;
        private int _heroHp;
        private int _heroMaxHp;
        private int _heroDmg;
        private int _heroXp;

        // ---------------- UI refs ----------------
        private Font _font;
        private Text _statusText;
        private Text _heroStatsText;
        private Text _logText;
        private Text _boardSummaryText;
        private RectTransform _gridRect;
        private RectTransform _viewportRect;
        private RectTransform _cellsLayerRect;

        /// <summary>1 = default (max zoom in). Min value fits the whole board in the viewport.</summary>
        private float _boardZoom = 1f;

        // ---------------- Lifecycle ----------------
        private void Awake()
        {
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            EnsureEventSystem();
            BuildUI();
            NewGame();
        }

        private static void EnsureEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem");
            go.AddComponent<EventSystem>();
            go.AddComponent<InputSystemUIInputModule>();
        }

        // ---------------- UI Construction ----------------
        private void BuildUI()
        {
            var canvasGo = new GameObject("DungeonSweeperCanvas",
                typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            var bg = new GameObject("Background", typeof(Image));
            bg.transform.SetParent(canvasGo.transform, false);
            Stretch(bg.GetComponent<RectTransform>());
            bg.GetComponent<Image>().color = BgColor;

            // Build the board first so all other UI elements overlay on top.
            BuildBoard(canvasGo.transform);

            var title = CreateText("Title", canvasGo.transform, "DUNGEON SWEEPER", 56, FontStyle.Bold, Color.white);
            var titleRt = title.rectTransform;
            titleRt.anchorMin = titleRt.anchorMax = new Vector2(0.5f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.anchoredPosition = new Vector2(0, -24);
            titleRt.sizeDelta = new Vector2(900, 70);

            _heroStatsText = CreateText("HeroStats", canvasGo.transform, "", 28, FontStyle.Bold, Color.white);
            var statsRt = _heroStatsText.rectTransform;
            statsRt.anchorMin = statsRt.anchorMax = new Vector2(0.5f, 1f);
            statsRt.pivot = new Vector2(0.5f, 1f);
            statsRt.anchoredPosition = new Vector2(0, -100);
            statsRt.sizeDelta = new Vector2(1200, 40);

            _statusText = CreateText("Status", canvasGo.transform, "", 30, FontStyle.Bold, Color.white);
            var statusRt = _statusText.rectTransform;
            statusRt.anchorMin = statusRt.anchorMax = new Vector2(0.5f, 1f);
            statusRt.pivot = new Vector2(0.5f, 1f);
            statusRt.anchoredPosition = new Vector2(0, -150);
            statusRt.sizeDelta = new Vector2(1200, 40);

            _logText = CreateText("Log", canvasGo.transform, "", 22, FontStyle.Normal, new Color(0.78f, 0.82f, 0.90f));
            var logRt = _logText.rectTransform;
            logRt.anchorMin = logRt.anchorMax = new Vector2(0.5f, 0f);
            logRt.pivot = new Vector2(0.5f, 0f);
            logRt.anchoredPosition = new Vector2(0, 110);
            logRt.sizeDelta = new Vector2(1200, 30);

            var hint = CreateText("Hint", canvasGo.transform,
                "Drag board to pan     Mouse wheel: zoom (full map ↔ current)     Left click: explore / strike again (only frontier)     Right click: flag (not while fighting)",
                20, FontStyle.Normal, new Color(0.62f, 0.66f, 0.74f));
            var hintRt = hint.rectTransform;
            hintRt.anchorMin = hintRt.anchorMax = new Vector2(0.5f, 0f);
            hintRt.pivot = new Vector2(0.5f, 0f);
            hintRt.anchoredPosition = new Vector2(0, 80);
            hintRt.sizeDelta = new Vector2(1200, 28);

            BuildBoardSummaryPanel(canvasGo.transform);

            var restart = CreateButton("Restart", canvasGo.transform, "New Run");
            var restartRt = restart.GetComponent<RectTransform>();
            restartRt.anchorMin = restartRt.anchorMax = new Vector2(0.5f, 0f);
            restartRt.pivot = new Vector2(0.5f, 0f);
            restartRt.anchoredPosition = new Vector2(0, 20);
            restartRt.sizeDelta = new Vector2(220, 56);
            restart.onClick.AddListener(NewGame);

        }

        private void BuildBoardSummaryPanel(Transform parent)
        {
            var panelGo = new GameObject("BoardSummary", typeof(Image));
            panelGo.transform.SetParent(parent, false);
            var panelRt = panelGo.GetComponent<RectTransform>();
            panelRt.anchorMin = panelRt.anchorMax = new Vector2(1f, 0.5f);
            panelRt.pivot = new Vector2(1f, 0.5f);
            panelRt.anchoredPosition = new Vector2(-40, -40);
            panelRt.sizeDelta = new Vector2(360, 520);
            panelGo.GetComponent<Image>().color = new Color(0.16f, 0.18f, 0.22f, 0.92f);

            var header = CreateText("BoardSummaryHeader", panelGo.transform,
                "DUNGEON CONTENTS", 24, FontStyle.Bold, new Color(0.95f, 0.92f, 0.78f));
            var headerRt = header.rectTransform;
            headerRt.anchorMin = new Vector2(0f, 1f);
            headerRt.anchorMax = new Vector2(1f, 1f);
            headerRt.pivot = new Vector2(0.5f, 1f);
            headerRt.anchoredPosition = new Vector2(0, -16);
            headerRt.sizeDelta = new Vector2(0, 30);

            _boardSummaryText = CreateText("BoardSummaryBody", panelGo.transform,
                "", 22, FontStyle.Normal, new Color(0.88f, 0.90f, 0.94f));
            _boardSummaryText.alignment = TextAnchor.UpperLeft;
            _boardSummaryText.supportRichText = true;
            var bodyRt = _boardSummaryText.rectTransform;
            bodyRt.anchorMin = new Vector2(0f, 0f);
            bodyRt.anchorMax = new Vector2(1f, 1f);
            bodyRt.pivot = new Vector2(0.5f, 0.5f);
            bodyRt.offsetMin = new Vector2(20, 16);
            bodyRt.offsetMax = new Vector2(-20, -54);
        }

        private void BuildBoard(Transform parent)
        {
            var viewportGo = new GameObject("BoardViewport", typeof(Image), typeof(RectMask2D), typeof(BoardPanInput));
            viewportGo.transform.SetParent(parent, false);
            _viewportRect = viewportGo.GetComponent<RectTransform>();
            _viewportRect.anchorMin = Vector2.zero;
            _viewportRect.anchorMax = Vector2.one;
            _viewportRect.pivot = new Vector2(0.5f, 0.5f);
            _viewportRect.sizeDelta = Vector2.zero;
            _viewportRect.anchoredPosition = Vector2.zero;
            viewportGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0f);

            var gridGo = new GameObject("Grid");
            gridGo.transform.SetParent(viewportGo.transform, false);
            _gridRect = gridGo.AddComponent<RectTransform>();
            _gridRect.anchorMin = _gridRect.anchorMax = new Vector2(0f, 1f);
            _gridRect.pivot = new Vector2(0f, 1f);
            float gridW = Width * CellSize + (Width - 1) * CellSpacing;
            float gridH = Height * CellSize + (Height - 1) * CellSpacing;
            _gridRect.sizeDelta = new Vector2(gridW, gridH);
            _gridRect.anchoredPosition = Vector2.zero;

            var cellsLayer = new GameObject("CellsLayer");
            cellsLayer.transform.SetParent(_gridRect, false);
            _cellsLayerRect = cellsLayer.AddComponent<RectTransform>();
            _cellsLayerRect.anchorMin = new Vector2(0f, 1f);
            _cellsLayerRect.anchorMax = new Vector2(0f, 1f);
            _cellsLayerRect.pivot = new Vector2(0f, 1f);
            _cellsLayerRect.sizeDelta = _gridRect.sizeDelta;
            _cellsLayerRect.anchoredPosition = Vector2.zero;
            viewportGo.GetComponent<BoardPanInput>().Init(this);

            _cells = new Cell[Width, Height];
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    _cells[x, y] = new Cell
                    {
                        X = x,
                        Y = y
                    };
                }
            }
        }

        private Text CreateText(string name, Transform parent, string text, int size, FontStyle style, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = _font;
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = TextAnchor.MiddleCenter;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        private Button CreateButton(string name, Transform parent, string label)
        {
            var go = new GameObject(name, typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = new Color(0.30f, 0.55f, 0.85f);

            var btn = go.GetComponent<Button>();
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.10f, 1.10f, 1.10f, 1f);
            colors.pressedColor = new Color(0.80f, 0.80f, 0.80f, 1f);
            colors.selectedColor = Color.white;
            btn.colors = colors;

            var textGo = new GameObject("Text", typeof(RectTransform));
            textGo.transform.SetParent(go.transform, false);
            Stretch((RectTransform)textGo.transform);
            var t = textGo.AddComponent<Text>();
            t.font = _font;
            t.text = label;
            t.fontSize = 28;
            t.fontStyle = FontStyle.Bold;
            t.color = Color.white;
            t.alignment = TextAnchor.MiddleCenter;
            t.raycastTarget = false;
            return btn;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;
        }

        // ---------------- Game lifecycle ----------------
        public void NewGame()
        {
            _gameOver = false;

            _boardZoom = 1f;
            if (_gridRect != null)
            {
                _gridRect.localScale = Vector3.one;
                _gridRect.anchoredPosition = Vector2.zero;
            }

            _heroLevel = 1;
            _heroMaxHp = BaseMaxHp;
            _heroHp = _heroMaxHp;
            _heroDmg = BaseDmg;
            _heroXp = 0;

            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                var c = _cells[x, y];
                c.Content = Content.Empty;
                c.Hp = c.MaxHp = c.Dmg = 0;
                c.Heal = c.Xp = 0;
                c.Revealed = false;
                c.Flagged = false;
                c.Engaged = false;
                c.Consumed = false;
                ReleaseCellView(c);
            }

            int spawnX = Random.Range(0, Width);
            int spawnY = Random.Range(0, Height);
            PlaceContents(spawnX, spawnY);
            var startupDirty = new HashSet<int>();
            ResolveCell(_cells[spawnX, spawnY], startupDirty);
            CenterViewOn(spawnX, spawnY);

            SetLog($"You awaken at ({spawnX},{spawnY}). Explore from revealed edges.");
            _statusText.text = "Find the boss. You can only reveal tiles adjacent to open tiles.";
            _statusText.color = Color.white;
            RepaintAll();
        }

        private void PlaceContents(int safeX, int safeY)
        {
            // Forbidden zone: clicked cell + its 8 neighbors stay empty.
            var safe = new HashSet<int>();
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = safeX + dx, ny = safeY + dy;
                if (InBounds(nx, ny)) safe.Add(ny * Width + nx);
            }

            var pool = new List<int>(Width * Height);
            for (int i = 0; i < Width * Height; i++)
                if (!safe.Contains(i)) pool.Add(i);
            ShuffleInPlace(pool);

            int cursor = 0;

            // Boss first - pick from pool head.
            if (cursor < pool.Count)
            {
                var (bx, by) = IndexToXY(pool[cursor++]);
                var c = _cells[bx, by];
                c.Content = Content.Boss;
                c.MaxHp = c.Hp = BossHp;
                c.Dmg = BossDmg;
            }

            foreach (var (hp, dmg, count) in MonsterTiers)
            {
                for (int i = 0; i < count && cursor < pool.Count; i++)
                {
                    var (mx, my) = IndexToXY(pool[cursor++]);
                    var c = _cells[mx, my];
                    c.Content = Content.Monster;
                    c.MaxHp = c.Hp = hp;
                    c.Dmg = dmg;
                }
            }

            for (int i = 0; i < HealCells && cursor < pool.Count; i++)
            {
                var (hx, hy) = IndexToXY(pool[cursor++]);
                var c = _cells[hx, hy];
                c.Content = Content.Heal;
                c.Heal = HealAmount;
            }

            for (int i = 0; i < XpCells && cursor < pool.Count; i++)
            {
                var (xx, xy) = IndexToXY(pool[cursor++]);
                var c = _cells[xx, xy];
                c.Content = Content.Xp;
                c.Xp = XpFromCell;
            }
        }

        // ---------------- Input entry points ----------------
        public void OnLeftClick(int x, int y)
        {
            if (_gameOver) return;
            var c = _cells[x, y];
            if (c.Flagged) return;
            // Tile is interactable while: hidden, mid-fight, or a revealed-but-unused pickup.
            bool pickupReady = c.Revealed && !c.Consumed && (c.Content == Content.Heal || c.Content == Content.Xp);
            if (c.Revealed && !pickupReady) return;

            if (!c.Revealed && !HasRevealedNeighbor(x, y))
            {
                SetLog("You can only explore a tile adjacent to an opened tile.");
                return;
            }

            var dirty = new HashSet<int>();
            ResolveCell(c, dirty);
            if (!_gameOver) RepaintDirty(dirty);
        }

        public void OnRightClick(int x, int y)
        {
            if (_gameOver) return;
            var c = _cells[x, y];
            if (c.Revealed) return;
            if (c.Engaged) return;
            c.Flagged = !c.Flagged;
            var dirty = new HashSet<int>();
            MarkDirtyCellAndNeighbors(c.X, c.Y, dirty);
            RepaintDirty(dirty);
        }

        // ---------------- Resolution ----------------
        private void ResolveCell(Cell c, HashSet<int> dirty)
        {
            switch (c.Content)
            {
                case Content.Empty:
                    c.Revealed = true;
                    MarkDirtyCellAndNeighbors(c.X, c.Y, dirty);
                    if (Threat(c.X, c.Y) == 0) FloodReveal(c.X, c.Y, dirty);
                    SetLog("Empty room.");
                    break;

                case Content.Heal:
                    if (!c.Revealed)
                    {
                        c.Revealed = true;
                        MarkDirtyCellAndNeighbors(c.X, c.Y, dirty);
                        SetLog($"Healing fountain (+{c.Heal} HP). Click again to drink.");
                    }
                    else
                    {
                        int healed = Mathf.Min(c.Heal, _heroMaxHp - _heroHp);
                        _heroHp += healed;
                        c.Consumed = true;
                        MarkDirtyCellAndNeighbors(c.X, c.Y, dirty);
                        SetLog(healed > 0
                            ? $"Drank from the fountain. Restored {healed} HP."
                            : "The fountain is empty - your wounds are already mended.");
                    }
                    break;

                case Content.Xp:
                    if (!c.Revealed)
                    {
                        c.Revealed = true;
                        MarkDirtyCellAndNeighbors(c.X, c.Y, dirty);
                        SetLog($"Arcane glyph (+{c.Xp} XP). Click again to study.");
                    }
                    else
                    {
                        GainXp(c.Xp);
                        c.Consumed = true;
                        MarkDirtyCellAndNeighbors(c.X, c.Y, dirty);
                        SetLog($"Studied the glyph. Gained {c.Xp} XP.");
                    }
                    break;

                case Content.Monster:
                case Content.Boss:
                    Fight(c, dirty);
                    break;
            }

            if (_heroHp <= 0)
            {
                _heroHp = 0;
                LoseGame();
            }
        }

        /// <summary>One exchange: both sides hit simultaneously, every click.</summary>
        private void Fight(Cell c, HashSet<int> dirty)
        {
            string foe = c.Content == Content.Boss ? "BOSS" : "monster";
            int heroHit = _heroDmg;
            int foeHit = c.Dmg;

            c.Hp = Mathf.Max(0, c.Hp - heroHit);
            _heroHp -= foeHit;
            MarkDirtyCellAndNeighbors(c.X, c.Y, dirty);

            if (c.Hp <= 0)
            {
                c.Revealed = true;
                c.Engaged = false;
                int xp = c.MaxHp + c.Dmg;
                GainXp(xp);

                string suffix = foeHit == 0 ? "untouched." : $"taking {foeHit} damage.";
                if (c.Content == Content.Boss)
                {
                    SetLog($"You slew the BOSS {suffix} +{xp} XP.");
                    if (_heroHp > 0) WinGame();
                    return;
                }

                SetLog($"Slew {foe} (HP {c.MaxHp}/DMG {c.Dmg}) {suffix} +{xp} XP.");
                return;
            }

            c.Engaged = true;
            SetLog($"You hit the {foe} for {heroHit} (now {c.Hp} HP). It hits you for {foeHit}.");
        }

        private void GainXp(int amount)
        {
            _heroXp += amount;
            while (_heroLevel <= XpThresholds.Length && _heroXp >= XpThresholds[_heroLevel - 1])
            {
                _heroLevel++;
                _heroMaxHp += HpPerLevel;
                _heroHp = _heroMaxHp;
                _heroDmg += DmgPerLevel;
                AppendLog($" Level up! L{_heroLevel} +{HpPerLevel} HP +{DmgPerLevel} DMG (full heal).");
                if (_heroLevel > XpThresholds.Length) break;
            }
        }

        private void FloodReveal(int sx, int sy, HashSet<int> dirty)
        {
            var stack = new Stack<Vector2Int>();
            stack.Push(new Vector2Int(sx, sy));
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                int x = p.x, y = p.y;
                var c = _cells[x, y];
                if (c.Content != Content.Empty) continue;
                if (c.Flagged) continue;

                // Click handler reveals the seed before calling us; still expand from it when it's a zero-threat room.
                if (!c.Revealed)
                {
                    c.Revealed = true;
                    MarkDirtyCellAndNeighbors(x, y, dirty);
                }

                if (Threat(x, y) != 0) continue;

                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx, ny = y + dy;
                    if (!InBounds(nx, ny)) continue;
                    var nc = _cells[nx, ny];
                    if (nc.Flagged || nc.Revealed) continue;
                    if (nc.IsThreat) continue;

                    if (nc.Content == Content.Empty)
                    {
                        if (Threat(nx, ny) == 0)
                            stack.Push(new Vector2Int(nx, ny));
                        else
                        {
                            nc.Revealed = true;
                            MarkDirtyCellAndNeighbors(nx, ny, dirty);
                        }
                    }
                    else if (nc.Content == Content.Heal || nc.Content == Content.Xp)
                    {
                        nc.Revealed = true;
                        MarkDirtyCellAndNeighbors(nx, ny, dirty);
                    }
                }
            }
        }

        // ---------------- End states ----------------
        private void LoseGame()
        {
            _gameOver = true;
            // Reveal everything so the player can see what they missed.
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                _cells[x, y].Revealed = true;
            RepaintAll();
            _statusText.text = "You fell in the dungeon.";
            _statusText.color = new Color(1f, 0.4f, 0.4f);
        }

        private void WinGame()
        {
            _gameOver = true;
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                _cells[x, y].Revealed = true;
            RepaintAll();
            _statusText.text = "Victory! The boss is slain.";
            _statusText.color = new Color(0.4f, 1f, 0.5f);
        }

        // ---------------- Threat / repaint ----------------
        private int Threat(int x, int y)
        {
            int t = 0;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                int nx = x + dx, ny = y + dy;
                if (!InBounds(nx, ny)) continue;
                var nc = _cells[nx, ny];
                if (nc.IsThreat) t += nc.Hp * nc.Dmg;
            }
            return t;
        }

        private void RepaintAll()
        {
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                RepaintCell(_cells[x, y]);
            UpdateHeroStatsText();
            UpdateBoardSummary();
        }

        private void RepaintDirty(HashSet<int> dirty)
        {
            foreach (int index in dirty)
            {
                var (x, y) = IndexToXY(index);
                RepaintCell(_cells[x, y]);
            }
            UpdateHeroStatsText();
            UpdateBoardSummary();
        }

        private void UpdateBoardSummary()
        {
            if (_boardSummaryText == null) return;

            int bossKilled = 0;
            var tierKilled = new int[MonsterTiers.Length];
            int healUsed = 0, xpUsed = 0;
            int revealed = 0;

            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                var c = _cells[x, y];
                if (c.Revealed) revealed++;

                switch (c.Content)
                {
                    case Content.Boss:
                        if (c.Hp <= 0 && c.MaxHp > 0) bossKilled = 1;
                        break;
                    case Content.Monster:
                        if (c.Hp <= 0 && c.MaxHp > 0)
                        {
                            for (int i = 0; i < MonsterTiers.Length; i++)
                            {
                                if (MonsterTiers[i].hp == c.MaxHp && MonsterTiers[i].dmg == c.Dmg)
                                {
                                    tierKilled[i]++;
                                    break;
                                }
                            }
                        }
                        break;
                    case Content.Heal:
                        if (c.Consumed) healUsed++;
                        break;
                    case Content.Xp:
                        if (c.Consumed) xpUsed++;
                        break;
                }
            }

            int hidden = Width * Height - revealed;

            string Color(string hex, string s) => $"<color=#{hex}>{s}</color>";

            var sb = new System.Text.StringBuilder();

            sb.Append(Color("F0C040", "<b>Boss</b>")).Append("\n  ");
            if (bossKilled > 0)
                sb.Append(Color("F0C040", "DEFEATED"));
            else
                sb.Append(Color("E04848", $"{BossHp} HP / {BossDmg} DMG"));
            sb.Append("\n\n");

            sb.Append(Color("E0A0A0", "<b>Monsters</b>")).Append("\n");
            for (int i = 0; i < MonsterTiers.Length; i++)
            {
                var (hp, dmg, count) = MonsterTiers[i];
                int alive = count - tierKilled[i];
                string label = i == 0 ? "Weak  " : i == 1 ? "Medium" : "Strong";
                sb.Append("  ")
                  .Append(label)
                  .Append($"  {hp}/{dmg}  ")
                  .Append(alive == 0
                      ? Color("808080", $"{alive} / {count}")
                      : Color("E0A0A0", $"{alive} / {count}"))
                  .Append("\n");
            }
            sb.Append("\n");

            sb.Append(Color("8CD08C", "<b>Healing fountains</b>")).Append("\n  ")
              .Append($"left {HealCells - healUsed} / {HealCells}")
              .Append("    ")
              .Append($"+{HealAmount} HP each")
              .Append("\n\n");

            sb.Append(Color("C0A0E0", "<b>Arcane glyphs</b>")).Append("\n  ")
              .Append($"left {XpCells - xpUsed} / {XpCells}")
              .Append("    ")
              .Append($"+{XpFromCell} XP each")
              .Append("\n\n");

            sb.Append(Color("9AB0C8", "<b>Tiles</b>")).Append("\n  ")
              .Append($"hidden {hidden}    revealed {revealed}");

            _boardSummaryText.text = sb.ToString();
        }

        private bool ShouldRenderCell(Cell c)
        {
            if (c.Revealed || c.Flagged || c.Engaged) return true;
            if (_gameOver && c.IsThreat) return true;
            return HasRevealedNeighbor(c.X, c.Y);
        }

        private void EnsureCellView(Cell c)
        {
            if (c.ViewRoot != null) return;
            if (_cellsLayerRect == null) return;

            var cellGo = new GameObject($"Cell_{c.X}_{c.Y}", typeof(Image), typeof(CellInput));
            var cellRt = cellGo.GetComponent<RectTransform>();
            cellRt.SetParent(_cellsLayerRect, false);
            cellRt.anchorMin = cellRt.anchorMax = new Vector2(0f, 1f);
            cellRt.pivot = new Vector2(0f, 1f);
            cellRt.sizeDelta = new Vector2(CellSize, CellSize);

            float span = CellSize + CellSpacing;
            cellRt.anchoredPosition = new Vector2(c.X * span, -c.Y * span);

            var img = cellGo.GetComponent<Image>();
            cellGo.GetComponent<CellInput>().Init(this, c.X, c.Y);

            var labelGo = new GameObject("Label", typeof(RectTransform));
            labelGo.transform.SetParent(cellRt, false);
            Stretch((RectTransform)labelGo.transform);
            var label = labelGo.AddComponent<Text>();
            label.font = _font;
            label.alignment = TextAnchor.MiddleCenter;
            label.fontSize = 30;
            label.fontStyle = FontStyle.Bold;
            label.text = string.Empty;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;

            c.ViewRoot = cellRt;
            c.Background = img;
            c.Label = label;
        }

        private void ReleaseCellView(Cell c)
        {
            if (c.ViewRoot == null) return;
            Destroy(c.ViewRoot.gameObject);
            c.ViewRoot = null;
            c.Background = null;
            c.Label = null;
        }

        private void RepaintCell(Cell c)
        {
            if (!ShouldRenderCell(c))
            {
                ReleaseCellView(c);
                return;
            }

            EnsureCellView(c);
            if (c.Background == null || c.Label == null) return;

            int x = c.X, y = c.Y;
            bool checker = ((x + y) & 1) == 0;

            if (_gameOver && (c.Content == Content.Monster || c.Content == Content.Boss) && c.Hp > 0)
            {
                c.Background.color = c.Content == Content.Boss
                    ? new Color(0.65f, 0.20f, 0.20f)
                    : new Color(0.55f, 0.25f, 0.25f);
                c.Label.text = c.Content == Content.Boss ? $"B\n{c.Hp}/{c.Dmg}" : $"{c.Hp}/{c.Dmg}";
                c.Label.color = Color.white;
                c.Label.fontSize = c.Content == Content.Boss ? 20 : 18;
                return;
            }

            if (!c.Revealed && c.Engaged && (c.Content == Content.Monster || c.Content == Content.Boss))
            {
                c.Background.color = checker ? EngagedTint : EngagedAlt;
                c.Label.text = c.Content == Content.Boss ? $"B {c.Hp}/{c.Dmg}" : $"{c.Hp}/{c.Dmg}";
                c.Label.color = Color.white;
                c.Label.fontSize = 20;
                return;
            }

            if (!c.Revealed)
            {
                bool frontier = HasRevealedNeighbor(x, y);
                c.Background.color = frontier
                    ? (checker ? FrontierColor : FrontierAlt)
                    : (checker ? BlockedColor : BlockedAlt);
                if (c.Flagged)
                {
                    c.Label.text = "F";
                    c.Label.color = FlagText;
                    c.Label.fontSize = 30;
                }
                else
                {
                    c.Label.text = string.Empty;
                }
                return;
            }

            // Revealed: pick a tint based on what was here. Consumed pickups become plain floor.
            switch (c.Content)
            {
                case Content.Heal:
                    c.Background.color = c.Consumed
                        ? (checker ? FloorColor : FloorAlt)
                        : (checker ? HealTint : HealTintAlt);
                    break;
                case Content.Xp:
                    c.Background.color = c.Consumed
                        ? (checker ? FloorColor : FloorAlt)
                        : (checker ? XpTint : XpTintAlt);
                    break;
                case Content.Boss:
                    c.Background.color = checker ? BossDownTint : BossDownAlt;
                    break;
                case Content.Monster:
                case Content.Empty:
                default:
                    c.Background.color = checker ? FloorColor : FloorAlt;
                    break;
            }

            if (c.Content == Content.Boss && c.Hp <= 0)
            {
                c.Label.text = "*";
                c.Label.color = new Color(0.45f, 0.30f, 0.05f);
                c.Label.fontSize = 40;
                return;
            }

            // Unconsumed pickup: show icon prominently regardless of neighbor threat.
            if (c.Content == Content.Heal && !c.Consumed)
            {
                c.Label.text = $"+{c.Heal}";
                c.Label.color = new Color(0.10f, 0.45f, 0.10f);
                c.Label.fontSize = 26;
                return;
            }
            if (c.Content == Content.Xp && !c.Consumed)
            {
                c.Label.text = $"x{c.Xp}";
                c.Label.color = new Color(0.40f, 0.15f, 0.55f);
                c.Label.fontSize = 26;
                return;
            }

            int t = Threat(x, y);
            if (t > 0)
            {
                c.Label.text = t.ToString();
                c.Label.color = ThreatColor(t);
                c.Label.fontSize = t >= 100 ? 20 : t >= 10 ? 24 : 28;
            }
            else
            {
                c.Label.text = string.Empty;
            }
        }

        private void UpdateHeroStatsText()
        {
            string xpPart = _heroLevel > XpThresholds.Length
                ? $"XP {_heroXp} (MAX)"
                : $"XP {_heroXp}/{XpThresholds[_heroLevel - 1]}";
            _heroStatsText.text =
                $"Lv {_heroLevel}    HP {_heroHp}/{_heroMaxHp}    DMG {_heroDmg}    {xpPart}";
        }

        private void SetLog(string msg)
        {
            _logText.text = msg;
        }

        private void AppendLog(string msg)
        {
            _logText.text += msg;
        }

        // ---------------- Utilities ----------------
        private static bool InBounds(int x, int y) => x >= 0 && x < Width && y >= 0 && y < Height;

        private void MarkDirtyCellAndNeighbors(int x, int y, HashSet<int> dirty)
        {
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx, ny = y + dy;
                if (!InBounds(nx, ny)) continue;
                dirty.Add(ny * Width + nx);
            }
        }

        private bool HasRevealedNeighbor(int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                int nx = x + dx, ny = y + dy;
                if (!InBounds(nx, ny)) continue;
                if (_cells[nx, ny].Revealed) return true;
            }
            return false;
        }

        private void CenterViewOn(int x, int y)
        {
            if (_gridRect == null || _viewportRect == null) return;
            float span = CellSize + CellSpacing;
            var cellCenterGridLocal = new Vector2(
                x * span + CellSize * 0.5f,
                -(y * span + CellSize * 0.5f));

            Vector3 vpCenterWorld = _viewportRect.TransformPoint(Vector3.zero);
            Vector3 cellCenterWorld = _gridRect.TransformPoint(new Vector3(cellCenterGridLocal.x, cellCenterGridLocal.y, 0f));
            _gridRect.position += vpCenterWorld - cellCenterWorld;
            SetGridAnchoredPosition(_gridRect.anchoredPosition);
        }

        private void PanBoard(Vector2 deltaPixels)
        {
            if (_gridRect == null) return;
            // Move content with the pointer to feel like dragging a map.
            SetGridAnchoredPosition(_gridRect.anchoredPosition + deltaPixels);
        }

        private void SetGridAnchoredPosition(Vector2 desired)
        {
            if (_gridRect == null || _viewportRect == null) return;
            float sx = Mathf.Abs(_gridRect.localScale.x);
            float sy = Mathf.Abs(_gridRect.localScale.y);
            float gw = _gridRect.rect.width * sx;
            float gh = _gridRect.rect.height * sy;
            float vw = _viewportRect.rect.width;
            float vh = _viewportRect.rect.height;
            float minX = vw - gw;
            float maxX = 0f;
            float minY = 0f;
            float maxY = gh - vh;
            if (minX > maxX) (minX, maxX) = (maxX, minX);
            if (minY > maxY) (minY, maxY) = (maxY, minY);
            _gridRect.anchoredPosition = new Vector2(
                Mathf.Clamp(desired.x, minX, maxX),
                Mathf.Clamp(desired.y, minY, maxY));
        }

        private float MinBoardZoom()
        {
            if (_gridRect == null || _viewportRect == null) return 0.05f;
            float gw = _gridRect.rect.width;
            float gh = _gridRect.rect.height;
            float vw = _viewportRect.rect.width;
            float vh = _viewportRect.rect.height;
            if (gw < 1e-3f || gh < 1e-3f || vw < 1e-3f || vh < 1e-3f) return 0.05f;
            float fit = Mathf.Min(vw / gw, vh / gh);
            return Mathf.Min(1f, fit);
        }

        internal void ZoomBoard(PointerEventData eventData)
        {
            if (_gridRect == null || _viewportRect == null) return;
            float scroll = eventData.scrollDelta.y;
            if (Mathf.Abs(scroll) < 0.01f) return;

            float minZ = MinBoardZoom();
            float oldZ = _boardZoom;
            float mult = 1f + scroll * 0.0012f;
            float newZ = Mathf.Clamp(oldZ * mult, minZ, 1f);
            if (Mathf.Approximately(newZ, oldZ)) return;

            Camera cam = eventData.pressEventCamera;
            if (!RectTransformUtility.ScreenPointToWorldPointInRectangle(
                    _viewportRect, eventData.position, cam, out Vector3 worldFocal))
                return;

            Vector3 localInGrid = _gridRect.InverseTransformPoint(worldFocal);
            _boardZoom = newZ;
            _gridRect.localScale = new Vector3(_boardZoom, _boardZoom, 1f);

            Vector3 worldAfter = _gridRect.TransformPoint(localInGrid);
            _gridRect.position += worldFocal - worldAfter;
            SetGridAnchoredPosition(_gridRect.anchoredPosition);
        }

        private static (int x, int y) IndexToXY(int i) => (i % Width, i / Width);

        private static void ShuffleInPlace<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        // ---------------- Per-cell click handler ----------------
        public sealed class CellInput : MonoBehaviour, IPointerClickHandler
        {
            private MinesweeperBootstrap _game;
            private int _x;
            private int _y;

            public void Init(MinesweeperBootstrap game, int x, int y)
            {
                _game = game;
                _x = x;
                _y = y;
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                if (_game == null) return;
                if (eventData.button == PointerEventData.InputButton.Left)
                    _game.OnLeftClick(_x, _y);
                else if (eventData.button == PointerEventData.InputButton.Right)
                    _game.OnRightClick(_x, _y);
            }
        }

        public sealed class BoardPanInput : MonoBehaviour, IBeginDragHandler, IDragHandler, IScrollHandler
        {
            private MinesweeperBootstrap _game;

            public void Init(MinesweeperBootstrap game)
            {
                _game = game;
            }

            public void OnBeginDrag(PointerEventData eventData)
            {
            }

            public void OnDrag(PointerEventData eventData)
            {
                if (_game == null) return;
                _game.PanBoard(eventData.delta);
            }

            public void OnScroll(PointerEventData eventData)
            {
                if (_game == null) return;
                _game.ZoomBoard(eventData);
            }
        }
    }
}
