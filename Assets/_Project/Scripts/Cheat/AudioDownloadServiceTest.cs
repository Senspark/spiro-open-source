using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using Spiro.Shared;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using AudioType = UnityEngine.AudioType;

namespace Spiro.Test.Audio
{
    /// <summary>
    /// Drop this on a GameObject in an empty scene to test AudioDownloadService.
    /// Bootstraps UserService, ServerApiCall, and AudioDownloadService the same way
    /// LoadingSceneManager does — no LoadingScene needed.
    /// </summary>
    public class AudioDownloadServiceTest : MonoBehaviour
    {
        // ── References built at runtime ───────────────────────────────────────────
        private AudioSource          _audioSource;
        private AudioDownloadService _service;

        // UI
        private GameObject   _canvas;
        private ScrollRect   _scrollRect;
        private Transform    _listContent;
        private Text         _statusLabel;
        private AudioClip    _currentClip;

        // Category filter bar
        private Transform    _categoryBarContent;
        private string       _activeFilter; // null = All
        private readonly List<(string Mode, Button Btn, Image Img)> _filterBtns = new();

        // Track rows
        private readonly List<TrackRow> _rows = new();

        private class TrackRow
        {
            public DownloadTrackConfig Config;
            public GameObject          Root;
            public Text                Label;
            public Button              DownloadBtn;
            public Button              PlayBtn;
            public Button              DeleteBtn;
        }

        // ── Bootstrap ─────────────────────────────────────────────────────────────

        private async UniTaskVoid Start()
        {
            BuildUI();
            SetStatus("Initializing server managers...");

            // Mirror LoadingSceneManager.SetupServerManagers():
            // UserService must exist before ServerApiCall references it.
            if (UserService.Instance == null)
            {
                var userService = new UserService();
                await userService.InitAsync();
            }

            if (ServerApiCall.Instance == null)
            {
                var serverApiCall = new ServerApiCall();
                serverApiCall.InitAsync().Forget();
                
            }

            // Spin up AudioDownloadService if not already present.
            _service = AudioDownloadService.Instance;
            if (_service == null)
            {
                var audioDownloadService = new AudioDownloadService();
                audioDownloadService.InitAsync().Forget();
            }

            _audioSource = gameObject.AddComponent<AudioSource>();

            SetStatus("Initializing AudioDownloadService...");
            try
            {
                await _service.Initialize();
            }
            catch (Exception ex)
            {
                SetStatus($"Init FAILED: {ex.Message}");
                return;
            }

            SetStatus("Ready — fetching track list...");
            await RefreshList();
        }

        // ── Refresh ───────────────────────────────────────────────────────────────

        private async UniTask RefreshList()
        {
            List<DownloadTrackConfig> tracks;
            try
            {
                tracks = _service.GetDownloadTracks();
            }
            catch (Exception ex)
            {
                SetStatus($"Fetch FAILED: {ex.Message}");
                return;
            }

            // Rebuild category filter buttons from server data
            RebuildCategoryBar(tracks);

            // Clear old rows
            foreach (var r in _rows) Destroy(r.Root);
            _rows.Clear();

            foreach (var cfg in tracks)
                AddRow(cfg);

            ApplyFilter();
            SetStatus($"Loaded {tracks.Count} tracks.");
            await UniTask.CompletedTask;
        }

        // ── Category filter bar ───────────────────────────────────────────────────

        private void RebuildCategoryBar(List<DownloadTrackConfig> tracks)
        {
            // Clear existing buttons
            foreach (var (_, _, _) in _filterBtns)
            {
                // children of _categoryBarContent destroyed below
            }
            _filterBtns.Clear();
            foreach (Transform child in _categoryBarContent)
                Destroy(child.gameObject);

            // Collect distinct non-empty modes in order of first appearance
            var modes = tracks
                .Select(t => t.Mode?.Trim().ToLower())
                .Where(m => !string.IsNullOrEmpty(m))
                .Distinct()
                .OrderBy(m => m)
                .ToList();

            AddFilterButton("All", null);
            foreach (var mode in modes)
                AddFilterButton(Capitalize(mode), mode);

            RefreshFilterButtonColors();
        }

        private void AddFilterButton(string label, string mode)
        {
            var btn = MakeButton(label, new Vector2(140, 58), () =>
            {
                _activeFilter = mode;
                RefreshFilterButtonColors();
                ApplyFilter();
            });
            btn.transform.SetParent(_categoryBarContent, false);
            var img = btn.GetComponent<Image>();
            _filterBtns.Add((mode, btn, img));
        }

        private void RefreshFilterButtonColors()
        {
            foreach (var (mode, _, img) in _filterBtns)
            {
                bool active = mode == _activeFilter;
                img.color = active
                    ? new Color(0.18f, 0.62f, 0.68f)  // teal = selected
                    : new Color(0.18f, 0.28f, 0.45f); // dark slate = idle
            }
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

        // ── Row builder ───────────────────────────────────────────────────────────

        private void AddRow(DownloadTrackConfig cfg)
        {
            var row = new TrackRow { Config = cfg };

            row.Root = new GameObject($"Row_{cfg.Key}", typeof(RectTransform));
            row.Root.transform.SetParent(_listContent, false);

            var rowBg = row.Root.AddComponent<Image>();
            rowBg.color = (_rows.Count % 2 == 0)
                ? new Color(0.11f, 0.14f, 0.20f, 0.90f)
                : new Color(0.15f, 0.18f, 0.26f, 0.90f);

            var hlg = row.Root.AddComponent<HorizontalLayoutGroup>();
            hlg.childControlWidth  = false;
            hlg.childControlHeight = true;
            hlg.spacing            = 4;
            hlg.padding            = new RectOffset(4, 4, 4, 4);

            var rt = row.Root.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(0, 50);

            // Label
            var labelGo = MakeText("");
            labelGo.transform.SetParent(row.Root.transform, false);
            labelGo.GetComponent<RectTransform>().sizeDelta = new Vector2(700, 50);
            var lf = labelGo.AddComponent<LayoutElement>();
            lf.preferredWidth = 700;
            row.Label = labelGo.GetComponent<Text>();

            // Download button
            row.DownloadBtn = MakeButton("DL",   new Vector2(52, 40), () => OnDownload(row).Forget(), new Color(0.20f, 0.48f, 0.72f));
            row.DownloadBtn.transform.SetParent(row.Root.transform, false);

            // Play button
            row.PlayBtn = MakeButton("Play", new Vector2(52, 40), () => OnPlay(row).Forget(), new Color(0.20f, 0.58f, 0.35f));
            row.PlayBtn.transform.SetParent(row.Root.transform, false);

            // Delete button
            row.DeleteBtn = MakeButton("Del",  new Vector2(52, 40), () => OnDelete(row), new Color(0.62f, 0.20f, 0.22f));
            row.DeleteBtn.transform.SetParent(row.Root.transform, false);

            RefreshRowButtons(row);
            _rows.Add(row);
        }

        private void RefreshRowButtons(TrackRow row)
        {
            bool downloaded = _service.IsDownloaded(row.Config.Key);
            row.DownloadBtn.interactable = !downloaded;
            row.PlayBtn.interactable     = downloaded;
            row.DeleteBtn.interactable   = downloaded;
            row.Label.color              = downloaded ? new Color(0.42f, 0.85f, 0.55f) : new Color(0.88f, 0.90f, 0.95f);

            string sizeStr;
            if (downloaded)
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

        // ── Actions ───────────────────────────────────────────────────────────────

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

        private async UniTask OnPlay(TrackRow row)
        {
            SetStatus($"Loading {row.Config.DisplayName}...");

            var path = _service.GetAudioUri(row.Config.Key);
            if (path == null)
            {
                SetStatus("File not found locally.");
                return;
            }

            var url = "file://" + path;
            using var req = UnityWebRequestMultimedia.GetAudioClip(url, AudioType.ACC);
            await req.SendWebRequest();

            if (req.result != UnityWebRequest.Result.Success)
            {
                SetStatus($"Load FAILED: {req.error}");
                return;
            }

            if (_currentClip != null) Destroy(_currentClip);
            _currentClip      = DownloadHandlerAudioClip.GetContent(req);
            _audioSource.clip = _currentClip;
            _audioSource.Play();
            SetStatus($"Playing: {row.Config.DisplayName}  ({path})");
        }

        private void OnDelete(TrackRow row)
        {
            if (_audioSource.isPlaying) _audioSource.Stop();
            bool ok = _service.DeleteAudio(row.Config.Key);
            SetStatus(ok ? $"Deleted {row.Config.Key}" : $"Delete failed for {row.Config.Key}");
            RefreshRowButtons(row);
        }

        // ── UI helpers ────────────────────────────────────────────────────────────

        private void BuildUI()
        {
            _canvas = new GameObject("TestCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = _canvas.GetComponent<Canvas>();
            canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = _canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);

            // Header background (behind status bar + action buttons)
            var headerBg = new GameObject("HeaderBg", typeof(RectTransform), typeof(Image));
            headerBg.transform.SetParent(_canvas.transform, false);
            headerBg.GetComponent<Image>().color = new Color(0.08f, 0.10f, 0.16f, 1f);
            var hbrt = headerBg.GetComponent<RectTransform>();
            hbrt.anchorMin        = new Vector2(0, 1);
            hbrt.anchorMax        = new Vector2(1, 1);
            hbrt.pivot            = new Vector2(0.5f, 1);
            hbrt.sizeDelta        = new Vector2(0, 155);
            hbrt.anchoredPosition = Vector2.zero;

            // Status bar
            var statusGo = MakeText("Initializing...", fontSize: 28);
            statusGo.transform.SetParent(_canvas.transform, false);
            var srt = statusGo.GetComponent<RectTransform>();
            srt.anchorMin = new Vector2(0, 1);
            srt.anchorMax = new Vector2(1, 1);
            srt.pivot     = new Vector2(0.5f, 1);
            srt.sizeDelta = new Vector2(0, 80);
            srt.anchoredPosition = Vector2.zero;
            _statusLabel  = statusGo.GetComponent<Text>();
            _statusLabel.color = new Color(0.78f, 0.94f, 1.0f);

            // Refresh button
            var refreshBtn = MakeButton("Refresh List", new Vector2(200, 60), () => RefreshList().Forget(), new Color(0.18f, 0.55f, 0.62f));
            refreshBtn.transform.SetParent(_canvas.transform, false);
            var rrt = refreshBtn.GetComponent<RectTransform>();
            rrt.anchorMin = new Vector2(0, 1);
            rrt.anchorMax = new Vector2(0, 1);
            rrt.pivot     = new Vector2(0, 1);
            rrt.anchoredPosition = new Vector2(10, -85);

            // Stop button
            var stopBtn = MakeButton("Stop", new Vector2(120, 60), () =>
            {
                _audioSource?.Stop();
                SetStatus("Stopped.");
            }, new Color(0.72f, 0.45f, 0.18f));
            stopBtn.transform.SetParent(_canvas.transform, false);
            var strt = stopBtn.GetComponent<RectTransform>();
            strt.anchorMin = new Vector2(0, 1);
            strt.anchorMax = new Vector2(0, 1);
            strt.pivot     = new Vector2(0, 1);
            strt.anchoredPosition = new Vector2(220, -85);

            // Delete-all button
            var delAllBtn = MakeButton("Delete All", new Vector2(150, 60), OnDeleteAll, new Color(0.65f, 0.22f, 0.25f));
            delAllBtn.transform.SetParent(_canvas.transform, false);
            var dart = delAllBtn.GetComponent<RectTransform>();
            dart.anchorMin = new Vector2(0, 1);
            dart.anchorMax = new Vector2(0, 1);
            dart.pivot     = new Vector2(0, 1);
            dart.anchoredPosition = new Vector2(350, -85);

            // ── Category filter bar ───────────────────────────────────────────────
            // Sits below the action buttons, full width, 75px tall.
            var catBarGo = new GameObject("CategoryBar", typeof(RectTransform), typeof(Image));
            catBarGo.transform.SetParent(_canvas.transform, false);
            catBarGo.GetComponent<Image>().color = new Color(0.08f, 0.08f, 0.12f, 1f);
            var catRt = catBarGo.GetComponent<RectTransform>();
            catRt.anchorMin       = new Vector2(0, 1);
            catRt.anchorMax       = new Vector2(1, 1);
            catRt.pivot           = new Vector2(0.5f, 1);
            catRt.sizeDelta       = new Vector2(0, 75);
            catRt.anchoredPosition = new Vector2(0, -155);

            // Horizontal scroll rect inside the bar so overflow modes can scroll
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

            // ── Scroll view for track list ────────────────────────────────────────
            // Starts below the category bar (-155 - 75 = -230).
            var scrollGo = new GameObject("ScrollView", typeof(RectTransform), typeof(ScrollRect), typeof(Image));
            scrollGo.transform.SetParent(_canvas.transform, false);
            scrollGo.GetComponent<Image>().color = new Color(0.1f, 0.1f, 0.1f, 0.9f);

            var scrollRt = scrollGo.GetComponent<RectTransform>();
            scrollRt.anchorMin = new Vector2(0, 0);
            scrollRt.anchorMax = new Vector2(1, 1);
            scrollRt.offsetMin = new Vector2(0, 0);
            scrollRt.offsetMax = new Vector2(0, -230);

            _scrollRect = scrollGo.GetComponent<ScrollRect>();
            _scrollRect.horizontal = false;

            // Viewport
            var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewport.transform.SetParent(scrollGo.transform, false);
            var vrt = viewport.GetComponent<RectTransform>();
            vrt.anchorMin = Vector2.zero; vrt.anchorMax = Vector2.one;
            vrt.offsetMin = Vector2.zero; vrt.offsetMax = Vector2.zero;
            _scrollRect.viewport = vrt;

            // Content
            var content = new GameObject("Content", typeof(RectTransform));
            content.transform.SetParent(viewport.transform, false);
            var crt = content.GetComponent<RectTransform>();
            crt.anchorMin = new Vector2(0, 1);
            crt.anchorMax = new Vector2(1, 1);
            crt.pivot     = new Vector2(0.5f, 1);
            crt.sizeDelta = Vector2.zero;
            _listContent  = content.transform;

            var vlg = content.AddComponent<VerticalLayoutGroup>();
            vlg.childControlWidth  = true;
            vlg.childControlHeight = false;
            vlg.spacing            = 4;
            vlg.padding            = new RectOffset(8, 8, 8, 8);

            var csf = content.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _scrollRect.content = crt;
        }

        private void OnDeleteAll()
        {
            if (_audioSource.isPlaying) _audioSource.Stop();
            _service.DeleteAllAudio();
            SetStatus("Deleted all tracks.");
            foreach (var r in _rows) RefreshRowButtons(r);
        }

        private void SetStatus(string msg)
        {
            LogManager.Log($"[AudioTest] {msg}");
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

        private static Button MakeButton(string label, Vector2 size, Action onClick, Color? btnColor = null)
        {
            var go  = new GameObject(label + "Btn", typeof(RectTransform), typeof(Image), typeof(Button));
            var img = go.GetComponent<Image>();
            img.color = btnColor ?? new Color(0.22f, 0.40f, 0.65f);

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
                fadeDuration     = 0.1f
            };

            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = size;

            var textGo = MakeText(label, fontSize: 22);
            textGo.transform.SetParent(go.transform, false);
            var trt = textGo.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero; trt.offsetMax = Vector2.zero;
            var btnText = textGo.GetComponent<Text>();
            btnText.alignment            = TextAnchor.MiddleCenter;
            btnText.resizeTextForBestFit = true;
            btnText.resizeTextMinSize    = 10;
            btnText.resizeTextMaxSize    = 22;

            return btn;
        }
    }
}
