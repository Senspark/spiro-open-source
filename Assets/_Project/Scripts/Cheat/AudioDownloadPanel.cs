using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using Spiro.Shared;
using UnityEngine;
using UnityEngine.UI;

namespace Spiro.Cheat
{
    /// <summary>
    /// Cheat overlay panel that exposes AudioDownloadService controls.
    /// Created programmatically by CheatManagerApp — no prefab needed.
    /// Call ShowPanel() / HidePanel() to toggle visibility.
    /// </summary>
    public class AudioDownloadPanel : MonoBehaviour
    {
        // ── State ─────────────────────────────────────────────────────────────
        private AudioDownloadService _service;
        private bool _isDownloadingAll;
        private Button _downloadAllBtn;

        // UI roots
        private GameObject _canvasRoot;
        private GameObject _panel;

        // Widgets
        private Text      _statusLabel;
        private Transform _listContent;
        private Transform _categoryBarContent;

        private string            _activeFilter;
        private readonly List<(string Mode, Button Btn, Image Img)> _filterBtns = new();
        private readonly List<TrackRow> _rows = new();

        private class TrackRow
        {
            public DownloadTrackConfig Config;
            public GameObject          Root;
            public Text                Label;
            public Button              DownloadBtn;
            public Button              DeleteBtn;
        }

        // ── Lifecycle ──────────────────────────────────────────────────────────

        private void Awake()
        {
            BuildCanvas();
            _panel.SetActive(false);
        }

        // ── Public panel control ───────────────────────────────────────────────

        public void ShowPanel()
        {
            _panel.SetActive(true);
            RefreshList().Forget();
        }

        public void HidePanel() => _panel?.SetActive(false);

        // ── Data ───────────────────────────────────────────────────────────────

        private async UniTaskVoid RefreshList()
        {
            _service = AudioDownloadService.Instance;
            if (_service == null)
            {
                SetStatus("AudioDownloadService not found.");
                return;
            }

            if (!_service.IsInitialized)
            {
                SetStatus("Initializing AudioDownloadService...");
                try   { await _service.Initialize(); }
                catch (Exception ex) { SetStatus($"Init FAILED: {ex.Message}"); return; }
            }

            List<DownloadTrackConfig> tracks;
            try   { tracks = _service.GetDownloadTracks(); }
            catch (Exception ex) { SetStatus($"Fetch FAILED: {ex.Message}"); return; }

            RebuildCategoryBar(tracks);

            foreach (var r in _rows) Destroy(r.Root);
            _rows.Clear();

            foreach (var cfg in tracks)
                AddRow(cfg);

            ApplyFilter();
            SetStatus($"Loaded {tracks.Count} tracks.");
        }

        // ── Category filter ────────────────────────────────────────────────────

        private void RebuildCategoryBar(List<DownloadTrackConfig> tracks)
        {
            _filterBtns.Clear();
            foreach (Transform child in _categoryBarContent)
                Destroy(child.gameObject);

            var modes = tracks
                .Select(t => t.Mode?.Trim().ToLower())
                .Where(m => !string.IsNullOrEmpty(m))
                .Distinct()
                .OrderBy(m => m)
                .ToList();

            AddFilterButton("All", null);
            foreach (var mode in modes)
                AddFilterButton(Capitalize(mode), mode);

            RefreshFilterColors();
        }

        private void AddFilterButton(string label, string mode)
        {
            var btn = MakeButton(label, new Vector2(140, 58), () =>
            {
                _activeFilter = mode;
                RefreshFilterColors();
                ApplyFilter();
            });
            btn.transform.SetParent(_categoryBarContent, false);
            _filterBtns.Add((mode, btn, btn.GetComponent<Image>()));
        }

        private void RefreshFilterColors()
        {
            foreach (var (mode, _, img) in _filterBtns)
                img.color = mode == _activeFilter
                    ? new Color(0.18f, 0.62f, 0.68f)
                    : new Color(0.18f, 0.28f, 0.45f);
        }

        private void ApplyFilter()
        {
            foreach (var row in _rows)
            {
                bool visible = _activeFilter == null
                    || string.Equals(row.Config.Mode?.Trim(), _activeFilter, StringComparison.OrdinalIgnoreCase);
                row.Root.SetActive(visible);
            }
        }

        private static string Capitalize(string s)
            => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0]) + s[1..];

        // ── Track row ──────────────────────────────────────────────────────────

        private void AddRow(DownloadTrackConfig cfg)
        {
            var row = new TrackRow { Config = cfg };

            row.Root = new GameObject($"Row_{cfg.Key}", typeof(RectTransform));
            row.Root.transform.SetParent(_listContent, false);

            var bg = row.Root.AddComponent<Image>();
            bg.color = (_rows.Count % 2 == 0)
                ? new Color(0.11f, 0.14f, 0.20f, 0.90f)
                : new Color(0.15f, 0.18f, 0.26f, 0.90f);

            var hlg = row.Root.AddComponent<HorizontalLayoutGroup>();
            hlg.childControlWidth  = false;
            hlg.childControlHeight = true;
            hlg.spacing            = 4;
            hlg.padding            = new RectOffset(4, 4, 4, 4);

            row.Root.GetComponent<RectTransform>().sizeDelta = new Vector2(0, 50);

            var labelGo = MakeText("");
            labelGo.transform.SetParent(row.Root.transform, false);
            labelGo.GetComponent<RectTransform>().sizeDelta = new Vector2(700, 50);
            labelGo.AddComponent<LayoutElement>().preferredWidth = 700;
            row.Label = labelGo.GetComponent<Text>();

            row.DownloadBtn = MakeButton("Download",  new Vector2(150, 40), () => OnDownload(row).Forget(), new Color(0.20f, 0.48f, 0.72f));
            row.DownloadBtn.transform.SetParent(row.Root.transform, false);

            row.DeleteBtn = MakeButton("Delete", new Vector2(100, 40), () => OnDelete(row), new Color(0.62f, 0.20f, 0.22f));
            row.DeleteBtn.transform.SetParent(row.Root.transform, false);

            RefreshRowButtons(row);
            _rows.Add(row);
        }

        private void RefreshRowButtons(TrackRow row)
        {
            bool downloaded = _service != null && _service.IsDownloaded(row.Config.Key);
            row.DownloadBtn.interactable = !downloaded && !_isDownloadingAll;
            row.DeleteBtn.interactable   = downloaded && !_isDownloadingAll;
            row.Label.color              = downloaded ? new Color(0.42f, 0.85f, 0.55f) : new Color(0.88f, 0.90f, 0.95f);

            string sizeStr;
            if (downloaded && _service != null)
            {
                var path = _service.GetAudioUri(row.Config.Key);
                sizeStr = path != null && File.Exists(path)
                    ? "disk:" + FormatFileSize(new FileInfo(path).Length)
                    : "disk:?";
            }
            else
            {
                sizeStr = row.Config.Size ?? "?";
            }

            string durStr = row.Config.Duration.HasValue
                ? FormatDuration(row.Config.Duration.Value)
                : "--:--";

            var modeStr  = row.Config.SecondaryMode != null
                ? $"{row.Config.Mode}/{row.Config.SecondaryMode}"
                : row.Config.Mode;
            var tempoStr = row.Config.Tempo.HasValue ? $"{row.Config.Tempo}BPM" : "";
            row.Label.text = string.IsNullOrEmpty(tempoStr)
                ? $"{row.Config.DisplayName}  [{modeStr}]  {sizeStr}  {durStr}"
                : $"{row.Config.DisplayName}  [{modeStr}]  {tempoStr}  {sizeStr}  {durStr}";
            row.Label.resizeTextForBestFit = true;
        }

        private static string FormatDuration(float totalSeconds)
        {
            var ts = TimeSpan.FromSeconds(totalSeconds);
            return ts.TotalHours >= 1
                ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
                : $"{ts.Minutes}:{ts.Seconds:D2}";
        }

        private static string FormatFileSize(long bytes)
        {
            if (bytes >= 1024 * 1024) return $"{bytes / (1024f * 1024f):F1}MB";
            if (bytes >= 1024)        return $"{bytes / 1024f:F1}KB";
            return $"{bytes}B";
        }

        // ── Actions ────────────────────────────────────────────────────────────

        private async UniTask OnDownload(TrackRow row)
        {
            SetStatus($"Downloading {row.Config.DisplayName}...");
            row.DownloadBtn.interactable = false;
            try
            {
                var path = await _service.DownloadTrack(row.Config.Key);
                SetStatus($"Downloaded: {path}");
            }
            catch (Exception ex)
            {
                SetStatus($"Download FAILED: {ex.Message}");
            }
            RefreshRowButtons(row);
        }

        private void OnDelete(TrackRow row)
        {
            bool ok = _service.DeleteAudio(row.Config.Key);
            SetStatus(ok ? $"Deleted {row.Config.Key}" : $"Delete failed for {row.Config.Key}");
            RefreshRowButtons(row);
        }

        private void OnDeleteAll()
        {
            _service?.DeleteAllAudio();
            SetStatus("Deleted all tracks.");
            foreach (var r in _rows) RefreshRowButtons(r);
        }

        private async UniTaskVoid OnDownloadAll()
        {
            if (_isDownloadingAll)
            {
                SetStatus("Download all already in progress...");
                return;
            }

            _isDownloadingAll = true;
            _downloadAllBtn.interactable = false;

            // One coalesced OnDownloadedTracksChanged for the whole batch instead of one per track —
            // each event makes every listener rebuild its full song list (see BeginBatch).
            _service.BeginBatch();
            try
            {
                var downloadableAudio = await _service.GetDownloadableAudioConfig();
                if (downloadableAudio.Count == 0)
                {
                    SetStatus("All tracks already downloaded!");
                    _isDownloadingAll = false;
                    _downloadAllBtn.interactable = true;
                    return;
                }

                SetStatus($"Starting download of {downloadableAudio.Count} tracks...");
                RefreshAllRowButtons();

                int successful = 0;
                int failed = 0;

                foreach (var audioConfig in downloadableAudio)
                {
                    try
                    {
                        SetStatus($"Downloading {audioConfig.DisplayName}... ({successful + failed + 1}/{downloadableAudio.Count})");
                        await _service.DownloadTrack(audioConfig.Key);
                        successful++;
                        RefreshAllRowButtons();
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        LogManager.LogError($"[AudioDownloadPanel] Failed to download {audioConfig.Key}: {ex.Message}");
                    }
                }

                SetStatus($"Download all complete! Downloaded: {successful}, Failed: {failed}");
            }
            catch (Exception ex)
            {
                SetStatus($"Download all FAILED: {ex.Message}");
                LogManager.LogError($"[AudioDownloadPanel] OnDownloadAll error: {ex}");
            }
            finally
            {
                _service.EndBatch();
                _isDownloadingAll = false;
                _downloadAllBtn.interactable = true;
                RefreshAllRowButtons();
            }
        }

        private void RefreshAllRowButtons()
        {
            foreach (var r in _rows)
                RefreshRowButtons(r);
        }

        // ── UI construction ────────────────────────────────────────────────────

        private void BuildCanvas()
        {
            _canvasRoot = new GameObject("AudioDownloadPanel_Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvasRoot.transform.SetParent(transform, false);

            var canvas = _canvasRoot.GetComponent<Canvas>();
            canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 200;

            var scaler = _canvasRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);

            _panel = new GameObject("Panel", typeof(RectTransform));
            _panel.transform.SetParent(_canvasRoot.transform, false);
            var panelRT = _panel.GetComponent<RectTransform>();
            panelRT.anchorMin = Vector2.zero;
            panelRT.anchorMax = Vector2.one;
            panelRT.offsetMin = panelRT.offsetMax = Vector2.zero;

            // Dark background
            var panelBg = _panel.AddComponent<Image>();
            panelBg.color = new Color(0.06f, 0.08f, 0.12f, 0.97f);

            BuildPanelContents(_panel.transform);
        }

        private void BuildPanelContents(Transform root)
        {
            // Layout (all Y offsets from top of panel):
            //   0      → -80   : header bar (title + X button)
            //  -80     → -140  : status label (60px)
            //  -140    → -210  : action buttons (70px)
            //  -210    → -285  : category filter bar (75px)
            //  -285    → bottom: track list scroll view

            // ── Header background ──────────────────────────────────────────────
            var headerBg = new GameObject("HeaderBg", typeof(RectTransform), typeof(Image));
            headerBg.transform.SetParent(root, false);
            headerBg.GetComponent<Image>().color = new Color(0.08f, 0.10f, 0.16f, 1f);
            var hbrt = headerBg.GetComponent<RectTransform>();
            hbrt.anchorMin        = new Vector2(0, 1);
            hbrt.anchorMax        = new Vector2(1, 1);
            hbrt.pivot            = new Vector2(0.5f, 1);
            hbrt.sizeDelta        = new Vector2(0, 80);
            hbrt.anchoredPosition = Vector2.zero;

            // Title — anchored top-left, leaves 90px on the right for the X button
            var titleGo = MakeText("Music Download Panel", fontSize: 30);
            titleGo.transform.SetParent(root, false);
            var trt = titleGo.GetComponent<RectTransform>();
            trt.anchorMin        = new Vector2(0, 1);
            trt.anchorMax        = new Vector2(0, 1);
            trt.pivot            = new Vector2(0, 1);
            trt.sizeDelta        = new Vector2(990, 80);
            trt.anchoredPosition = new Vector2(16, 0);
            var titleText = titleGo.GetComponent<Text>();
            titleText.color     = new Color(0.78f, 0.94f, 1.0f);
            titleText.alignment = TextAnchor.MiddleLeft;

            // X close button — anchored top-right
            var closeBtn = MakeButton("X", new Vector2(200, 200), HidePanel, new Color(0.55f, 0.16f, 0.16f), 44);
            closeBtn.transform.SetParent(root, false);
            var crt = closeBtn.GetComponent<RectTransform>();
            crt.anchorMin        = new Vector2(1, 1);
            crt.anchorMax        = new Vector2(1, 1);
            crt.pivot            = new Vector2(1, 1);
            crt.sizeDelta        = new Vector2(200, 200);
            crt.anchoredPosition = Vector2.zero;

            // ── Status label ───────────────────────────────────────────────────
            var statusGo = MakeText("Loading...", fontSize: 26);
            statusGo.transform.SetParent(root, false);
            var srt = statusGo.GetComponent<RectTransform>();
            srt.anchorMin        = new Vector2(0, 1);
            srt.anchorMax        = new Vector2(1, 1);
            srt.pivot            = new Vector2(0.5f, 1);
            srt.sizeDelta        = new Vector2(0, 60);
            srt.anchoredPosition = new Vector2(0, -80);
            _statusLabel = statusGo.GetComponent<Text>();
            _statusLabel.color = new Color(0.78f, 0.94f, 1.0f);

            // ── Action buttons — each positioned individually (same pattern as the test file) ──
            var refreshBtn = MakeButton("Refresh", new Vector2(200, 60), () => RefreshList().Forget(), new Color(0.18f, 0.55f, 0.62f));
            refreshBtn.transform.SetParent(root, false);
            var rrt = refreshBtn.GetComponent<RectTransform>();
            rrt.anchorMin        = new Vector2(0, 1);
            rrt.anchorMax        = new Vector2(0, 1);
            rrt.pivot            = new Vector2(0, 1);
            rrt.anchoredPosition = new Vector2(10, -145);

            var downloadAllBtn = MakeButton("Download All", new Vector2(190, 60), () => OnDownloadAll().Forget(), new Color(0.20f, 0.55f, 0.62f));
            downloadAllBtn.transform.SetParent(root, false);
            var daart = downloadAllBtn.GetComponent<RectTransform>();
            daart.anchorMin        = new Vector2(0, 1);
            daart.anchorMax        = new Vector2(0, 1);
            daart.pivot            = new Vector2(0, 1);
            daart.anchoredPosition = new Vector2(220, -145);
            _downloadAllBtn = downloadAllBtn;

            var delAllBtn = MakeButton("Delete All", new Vector2(170, 60), OnDeleteAll, new Color(0.65f, 0.22f, 0.25f));
            delAllBtn.transform.SetParent(root, false);
            var dart = delAllBtn.GetComponent<RectTransform>();
            dart.anchorMin        = new Vector2(0, 1);
            dart.anchorMax        = new Vector2(0, 1);
            dart.pivot            = new Vector2(0, 1);
            dart.anchoredPosition = new Vector2(430, -145);

            // ── Category filter bar ────────────────────────────────────────────
            var catBarGo = new GameObject("CategoryBar", typeof(RectTransform), typeof(Image));
            catBarGo.transform.SetParent(root, false);
            catBarGo.GetComponent<Image>().color = new Color(0.08f, 0.08f, 0.12f, 1f);
            var catRt = catBarGo.GetComponent<RectTransform>();
            catRt.anchorMin        = new Vector2(0, 1);
            catRt.anchorMax        = new Vector2(1, 1);
            catRt.pivot            = new Vector2(0.5f, 1);
            catRt.sizeDelta        = new Vector2(0, 75);
            catRt.anchoredPosition = new Vector2(0, -210);

            var catScrollGo = new GameObject("CatScrollView", typeof(RectTransform), typeof(ScrollRect));
            catScrollGo.transform.SetParent(catBarGo.transform, false);
            var catSrt = catScrollGo.GetComponent<RectTransform>();
            catSrt.anchorMin = Vector2.zero; catSrt.anchorMax = Vector2.one;
            catSrt.offsetMin = new Vector2(8, 6); catSrt.offsetMax = new Vector2(-8, -6);
            var catScroll = catScrollGo.GetComponent<ScrollRect>();
            catScroll.vertical   = false;
            catScroll.horizontal = true;

            var catViewport = new GameObject("CatViewport", typeof(RectTransform), typeof(RectMask2D));
            catViewport.transform.SetParent(catScrollGo.transform, false);
            var cvrt = catViewport.GetComponent<RectTransform>();
            cvrt.anchorMin = Vector2.zero; cvrt.anchorMax = Vector2.one;
            cvrt.offsetMin = Vector2.zero; cvrt.offsetMax = Vector2.zero;
            catScroll.viewport = cvrt;

            var catContent = new GameObject("CatContent", typeof(RectTransform));
            catContent.transform.SetParent(catViewport.transform, false);
            var ccrt = catContent.GetComponent<RectTransform>();
            ccrt.anchorMin = new Vector2(0, 0); ccrt.anchorMax = new Vector2(0, 1);
            ccrt.pivot     = new Vector2(0, 0.5f);
            ccrt.anchoredPosition = Vector2.zero;
            ccrt.sizeDelta        = Vector2.zero;
            _categoryBarContent   = catContent.transform;
            catScroll.content     = ccrt;

            var catHlg = catContent.AddComponent<HorizontalLayoutGroup>();
            catHlg.childControlWidth  = false;
            catHlg.childControlHeight = true;
            catHlg.spacing            = 10;
            catHlg.padding            = new RectOffset(4, 4, 0, 0);
            catHlg.childAlignment     = TextAnchor.MiddleLeft;

            var catCsf = catContent.AddComponent<ContentSizeFitter>();
            catCsf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

            // ── Track list scroll view (below header=80, status=60, actions=70, catbar=75 → 285) ──
            var scrollGo = new GameObject("ScrollView", typeof(RectTransform), typeof(ScrollRect), typeof(Image));
            scrollGo.transform.SetParent(root, false);
            scrollGo.GetComponent<Image>().color = new Color(0.1f, 0.1f, 0.1f, 0.9f);

            var scrollRt = scrollGo.GetComponent<RectTransform>();
            scrollRt.anchorMin = new Vector2(0, 0);
            scrollRt.anchorMax = new Vector2(1, 1);
            scrollRt.offsetMin = new Vector2(0, 0);
            scrollRt.offsetMax = new Vector2(0, -285);

            var scrollRect = scrollGo.GetComponent<ScrollRect>();
            scrollRect.horizontal = false;

            var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewport.transform.SetParent(scrollGo.transform, false);
            var vrt = viewport.GetComponent<RectTransform>();
            vrt.anchorMin = Vector2.zero; vrt.anchorMax = Vector2.one;
            vrt.offsetMin = Vector2.zero; vrt.offsetMax = Vector2.zero;
            scrollRect.viewport = vrt;

            var content = new GameObject("Content", typeof(RectTransform));
            content.transform.SetParent(viewport.transform, false);
            var crt2 = content.GetComponent<RectTransform>();
            crt2.anchorMin = new Vector2(0, 1);
            crt2.anchorMax = new Vector2(1, 1);
            crt2.pivot     = new Vector2(0.5f, 1);
            crt2.sizeDelta = Vector2.zero;
            _listContent  = content.transform;

            var vlg = content.AddComponent<VerticalLayoutGroup>();
            vlg.childControlWidth  = true;
            vlg.childControlHeight = false;
            vlg.spacing            = 4;
            vlg.padding            = new RectOffset(8, 8, 8, 8);

            var csf = content.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scrollRect.content = crt2;
        }

        // ── UI helpers ─────────────────────────────────────────────────────────

        private void SetStatus(string msg)
        {
            LogManager.Log($"[AudioDownloadPanel] {msg}");
            if (_statusLabel != null) _statusLabel.text = msg;
        }

        private static GameObject MakeText(string text, int fontSize = 24)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
            var t  = go.GetComponent<Text>();
            t.text      = text;
            t.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize  = fontSize;
            t.color     = Color.white;
            t.alignment = TextAnchor.MiddleLeft;
            return go;
        }

        private static Button MakeButton(string label, Vector2 size, Action onClick, Color? btnColor = null, int textSize = 22)
        {
            var go  = new GameObject(label + "Btn", typeof(RectTransform), typeof(Image), typeof(Button));
            go.GetComponent<Image>().color = btnColor ?? new Color(0.22f, 0.40f, 0.65f);

            var btn = go.GetComponent<Button>();
            btn.onClick.AddListener(() => onClick());
            btn.colors = new ColorBlock
            {
                normalColor      = new Color(1.00f, 1.00f, 1.00f, 1f),
                highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f),
                pressedColor     = new Color(0.72f, 0.72f, 0.72f, 1f),
                selectedColor    = new Color(1.05f, 1.05f, 1.05f, 1f),
                disabledColor    = new Color(0.40f, 0.40f, 0.40f, 0.48f),
                colorMultiplier  = 1f,
                fadeDuration     = 0.1f,
            };

            go.GetComponent<RectTransform>().sizeDelta = size;

            var textGo = MakeText(label, fontSize: textSize);
            textGo.transform.SetParent(go.transform, false);
            var trt = textGo.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero; trt.offsetMax = Vector2.zero;
            var btnText = textGo.GetComponent<Text>();
            btnText.alignment            = TextAnchor.MiddleCenter;
            btnText.resizeTextForBestFit = true;
            btnText.resizeTextMinSize    = 10;
            btnText.resizeTextMaxSize    = textSize;

            return btn;
        }
    }
}
