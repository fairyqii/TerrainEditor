using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace ModularBuilding.Pixel
{
    /// <summary>帧动画与导入（图片 / GIF / 视频）、导出 GIF</summary>
    public partial class BillboardPaintScreen
    {
        bool m_Playing;
        int m_PlayFrame;
        float m_PlayTime;
        PixelFrame m_FrameClipboard;
        InputField m_DurationField;
        Text m_FrameInfo;
        Button m_PlayButton;

        // ================================================================== 帧面板

        void BuildFramesPanel(RectTransform col)
        {
            // 帧缩略条
            var stripHost = new GameObject("Strip", typeof(RectTransform), typeof(Image));
            stripHost.transform.SetParent(col, false);
            stripHost.GetComponent<Image>().color = new Color(0, 0, 0, 0.25f);
            UIKit.SetSize(stripHost.GetComponent<Image>(), 64);
            var hl = stripHost.AddComponent<HorizontalLayoutGroup>();
            hl.padding = new RectOffset(4, 4, 4, 4);
            hl.spacing = 4;
            hl.childControlWidth = hl.childControlHeight = true;
            hl.childForceExpandWidth = hl.childForceExpandHeight = false;
            hl.childAlignment = TextAnchor.MiddleLeft;
            m_FrameStrip = (RectTransform)stripHost.transform;

            var row = m_UI.Row(col);
            m_UI.Button(row, "添加帧", AddFrame);
            m_UI.Button(row, "复制帧", CopyFrame);
            m_UI.Button(row, "粘贴帧", PasteFrame);
            m_UI.Button(row, "删除帧", DeleteFrame, -1, new Color(0.95f, 0.65f, 0.6f));

            row = m_UI.Row(col);
            m_UI.Label(row, "本帧时长(ms)", 13, UIKit.SubTextColor, 90);
            m_DurationField = m_UI.NumberField(row, Frame.durationMs, v =>
            {
                Frame.durationMs = Mathf.Clamp(Mathf.RoundToInt(v), 20, 10000);
                m_DurationField.SetTextWithoutNotify(Frame.durationMs.ToString());
                Push3D(true);
            }, 70);
            m_UI.Button(row, "全部帧用此时长", () =>
            {
                foreach (var f in m_Art.frames) f.durationMs = Frame.durationMs;
                SetStatus($"所有帧时长设为 {Frame.durationMs} ms");
                Push3D(true);
            });
            m_PlayButton = m_UI.Button(row, "▶ 播放", TogglePlay, 80);
            m_FrameInfo = m_UI.Label(col, "", 12, UIKit.SubTextColor);

            var hdr = m_UI.Label(col, "<b>导入（转换为画布尺寸的像素画，压缩到 15 色 + 透明）</b>", 13, UIKit.Accent);
            UIKit.SetSize(hdr, 22);
            row = m_UI.Row(col);
            m_UI.Button(row, "导入图片到本帧", ImportImage);
            m_UI.Button(row, "导入 GIF / 视频", ImportAnimation);
            m_UI.Button(row, "导出 GIF", ExportGif);
        }

        void RefreshFrameStrip()
        {
            if (m_FrameStrip == null) return;
            foreach (Transform c in m_FrameStrip)
            {
                var ri = c.GetComponentInChildren<RawImage>();
                if (ri != null && ri.texture != null) Destroy(ri.texture);
            }
            UIKit.Clear(m_FrameStrip);
            float aspect = m_Art.width / (float)m_Art.height;
            for (int i = 0; i < m_Art.frames.Count; i++)
            {
                int idx = i;
                var go = new GameObject($"Frame{i + 1}", typeof(RectTransform), typeof(Image), typeof(Button));
                go.transform.SetParent(m_FrameStrip, false);
                go.GetComponent<Image>().color = i == m_Frame ? UIKit.Accent : new Color(0.3f, 0.3f, 0.32f);
                go.GetComponent<Button>().onClick.AddListener(() => { StopPlay(); SelectFrame(idx); });
                float hgt = 54, wid = Mathf.Clamp(hgt * aspect, 30, 110);
                UIKit.SetSize(go.GetComponent<Image>(), hgt, wid, 0);
                var thumb = new GameObject("Thumb", typeof(RectTransform), typeof(RawImage));
                thumb.transform.SetParent(go.transform, false);
                UIKit.Anchor((RectTransform)thumb.transform, 0, 0, 1, 1);
                ((RectTransform)thumb.transform).offsetMin = new Vector2(3, 3);
                ((RectTransform)thumb.transform).offsetMax = new Vector2(-3, -3);
                var tex = new Texture2D(m_Art.width, m_Art.height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                var px = PixelTools.ToColors(m_Art.frames[i]);
                for (int k = 0; k < px.Length; k++) if (px[k].a == 0) px[k] = new Color32(20, 20, 22, 255);
                tex.SetPixels32(px);
                tex.Apply(false);
                var ri = thumb.GetComponent<RawImage>();
                ri.texture = tex;
                ri.raycastTarget = false;
                var num = m_UI.Label((RectTransform)go.transform, (i + 1).ToString(), 11, Color.white, -1, TextAnchor.UpperLeft);
                UIKit.Anchor(num.rectTransform, 0, 0, 1, 1);
                num.rectTransform.offsetMin = new Vector2(4, 0);
                num.gameObject.AddComponent<Outline>().effectColor = Color.black;
                num.raycastTarget = false;
            }
            int total = 0;
            foreach (var f in m_Art.frames) total += f.durationMs;
            if (m_FrameInfo != null)
                m_FrameInfo.text = $"第 {m_Frame + 1} / {m_Art.frames.Count} 帧（最多 {PixelArt.MaxFrames} 帧），总时长 {total} ms。每帧有自己的 16 色色盘";
        }

        void SelectFrame(int i)
        {
            m_Frame = Mathf.Clamp(i, 0, m_Art.frames.Count - 1);
            m_Canvas.frameIndex = m_Frame;
            m_Canvas.Refresh();
            RefreshPalette();
            SelectColor(m_Canvas.color);
            if (m_DurationField != null) m_DurationField.SetTextWithoutNotify(Frame.durationMs.ToString());
            RefreshFrameStrip();
            Push3D(true);
        }

        void AddFrame()
        {
            if (m_Art.frames.Count >= PixelArt.MaxFrames)
            {
                SetStatus($"最多 {PixelArt.MaxFrames} 帧", true);
                return;
            }
            // 新帧沿用当前帧的色盘和时长，内容为空
            var f = new PixelFrame(m_Art.width, m_Art.height)
            {
                palette = (Color32[])Frame.palette.Clone(),
                glow = (bool[])Frame.glow.Clone(),
                durationMs = Frame.durationMs,
            };
            m_Art.frames.Insert(m_Frame + 1, f);
            SelectFrame(m_Frame + 1);
        }

        void CopyFrame()
        {
            m_FrameClipboard = Frame.Clone();
            SetStatus($"已复制第 {m_Frame + 1} 帧");
        }

        void PasteFrame()
        {
            if (m_FrameClipboard == null)
            {
                SetStatus("还没有复制帧", true);
                return;
            }
            if (m_Art.frames.Count >= PixelArt.MaxFrames)
            {
                SetStatus($"最多 {PixelArt.MaxFrames} 帧", true);
                return;
            }
            m_Art.frames.Insert(m_Frame + 1, m_FrameClipboard.Clone());
            SelectFrame(m_Frame + 1);
            SetStatus("已粘贴为新帧");
        }

        void DeleteFrame()
        {
            if (m_Art.frames.Count <= 1)
            {
                SetStatus("至少保留 1 帧", true);
                return;
            }
            m_Art.frames.RemoveAt(m_Frame);
            m_Undo.Clear(); m_UndoFrame.Clear(); m_Redo.Clear(); m_RedoFrame.Clear();
            SelectFrame(Mathf.Min(m_Frame, m_Art.frames.Count - 1));
        }

        // ================================================================== 播放预览

        void TogglePlay()
        {
            if (m_Playing) StopPlay();
            else
            {
                if (m_Art.frames.Count < 2)
                {
                    SetStatus("只有 1 帧，添加帧后才能播放", true);
                    return;
                }
                m_Playing = true;
                m_PlayFrame = m_Frame;
                m_PlayTime = 0;
                m_PlayButton.GetComponentInChildren<Text>().text = "■ 停止";
                if (m_Screen != null) { m_Screen.playing = true; m_Screen.Restart(); }
            }
        }

        void StopPlay()
        {
            if (!m_Playing) return;
            m_Playing = false;
            m_PlayButton.GetComponentInChildren<Text>().text = "▶ 播放";
            if (m_Screen != null) { m_Screen.playing = false; m_Screen.HoldFrame = m_Frame; }
            m_Canvas.frameIndex = m_Frame;
            m_Canvas.Refresh();
        }

        /// <summary>播放时画布按帧时长切换显示（不改变当前编辑帧）</summary>
        void UpdatePlayback()
        {
            m_PlayTime += Time.unscaledDeltaTime * 1000f;
            if (m_PlayTime < m_Art.frames[m_PlayFrame].durationMs) return;
            m_PlayTime = 0;
            m_PlayFrame = (m_PlayFrame + 1) % m_Art.frames.Count;
            m_Canvas.frameIndex = m_PlayFrame;
            m_Canvas.Refresh();
        }

        // ================================================================== 导入

        RectTransform CanvasRoot => (RectTransform)m_Root.parent;

        /// <summary>导入图片：先显示转换结果，点“应用”才替换本帧和色盘</summary>
        void ImportImage()
        {
            FileBrowser.Pick(m_UI, CanvasRoot, "导入图片", PixelImporter.ImageExt, path =>
            {
                try
                {
                    var img = PixelImporter.LoadImage(path, out int w, out int h);
                    var f = PixelImporter.ToFrame(img, w, h, m_Art.width, m_Art.height);
                    f.durationMs = Frame.durationMs;
                    ShowImportPreview(new List<PixelFrame> { f }, $"{Path.GetFileName(path)}（{w}×{h}）→ {m_Art.width}×{m_Art.height}，{UsedColors(f)} 色", frames =>
                    {
                        RecordUndo();
                        m_Art.frames[m_Frame] = frames[0];
                        SelectFrame(m_Frame);
                        SetStatus("已导入图片，色盘已替换为图片的颜色");
                    });
                }
                catch (Exception e)
                {
                    SetStatus("导入失败：" + e.Message, true);
                }
            });
        }

        /// <summary>导入 GIF / 视频：输入要导出的帧数，按时长均分截取</summary>
        void ImportAnimation()
        {
            var exts = new List<string> { ".gif" };
            exts.AddRange(PixelImporter.VideoExt);
            FileBrowser.Pick(m_UI, CanvasRoot, "导入 GIF / 视频", exts.ToArray(), path => AskFrameCount(path));
        }

        void AskFrameCount(string path)
        {
            var (mask, box) = Dialog("AskFrames", new Vector2(480, 170));
            m_UI.Label(box, $"<b>导入</b> {Path.GetFileName(path)}", 16, Color.white);
            m_UI.Label(box, $"按“总时长 ÷ 帧数”均匀截取画面，每帧单独压缩到 16 色（最多 {PixelArt.MaxFrames} 帧）", 13, UIKit.SubTextColor);
            int count = 8;
            var row = m_UI.Row(box);
            m_UI.Label(row, "导出帧数", 14, UIKit.SubTextColor, 70);
            m_UI.NumberField(row, count, v => count = Mathf.Clamp(Mathf.RoundToInt(v), 1, PixelArt.MaxFrames), 60);
            m_UI.Space(row, 1).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;
            m_UI.Button(row, "取消", () => Destroy(mask.gameObject), 80);
            m_UI.Button(row, "开始", () =>
            {
                Destroy(mask.gameObject);
                StartImport(path, count);
            }, 80, new Color(0.55f, 0.85f, 0.55f));
        }

        void StartImport(string path, int count)
        {
            void Done(List<PixelFrame> frames, string desc) =>
                ShowImportPreview(frames, desc, result =>
                {
                    StopPlay();
                    m_Art.frames = result;
                    m_Undo.Clear(); m_UndoFrame.Clear(); m_Redo.Clear(); m_RedoFrame.Clear();
                    SelectFrame(0);
                    SetStatus($"已导入 {result.Count} 帧");
                });

            if (PixelImporter.IsGif(path))
            {
                try
                {
                    var frames = PixelImporter.FromGif(path, m_Art.width, m_Art.height, count);
                    Done(frames, $"{Path.GetFileName(path)} → {frames.Count} 帧");
                }
                catch (Exception e)
                {
                    SetStatus("导入失败：" + e.Message, true);
                }
                return;
            }
            SetStatus("正在截取视频画面…");
            StartCoroutine(PixelImporter.FromVideo(this, path, m_Art.width, m_Art.height, count,
                p => SetStatus($"正在截取视频画面… {p:P0}"),
                frames => Done(frames, $"{Path.GetFileName(path)} → {frames.Count} 帧"),
                err => SetStatus("视频导入失败：" + err, true)));
        }

        static int UsedColors(PixelFrame f)
        {
            int n = 0;
            foreach (var c in PixelTools.Usage(f)) if (c > 0) n++;
            return n;
        }

        /// <summary>导入结果预览：显示转换后的像素画，确认后才应用</summary>
        void ShowImportPreview(List<PixelFrame> frames, string desc, Action<List<PixelFrame>> apply)
        {
            var (mask, box) = Dialog("ImportPreview", new Vector2(720, 560));
            m_UI.Label(box, "<b>导入预览</b>  " + desc, 15, Color.white);

            var texes = new List<Texture2D>();
            var host = new GameObject("ImageHost", typeof(RectTransform));
            host.transform.SetParent(box, false);
            var hle = host.AddComponent<LayoutElement>();
            hle.flexibleHeight = 1;
            hle.minHeight = 360;
            var img = new GameObject("Image", typeof(RectTransform), typeof(RawImage));
            img.transform.SetParent(host.transform, false);
            var fit = img.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fit.aspectRatio = m_Art.width / (float)m_Art.height;
            var ri = img.GetComponent<RawImage>();
            foreach (var f in frames)
            {
                var t = new Texture2D(m_Art.width, m_Art.height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                var px = PixelTools.ToColors(f);
                for (int k = 0; k < px.Length; k++) if (px[k].a == 0) px[k] = new Color32(20, 20, 22, 255);
                t.SetPixels32(px);
                t.Apply(false);
                texes.Add(t);
            }
            ri.texture = texes[0];
            // 多帧时循环播放预览
            var player = img.AddComponent<PreviewPlayer>();
            player.Init(ri, texes, frames.ConvertAll(f => f.durationMs));

            // 色盘（只显示图中用到的颜色）
            var pal = m_UI.Row(box, 26);
            var phl = pal.GetComponent<HorizontalLayoutGroup>();
            phl.spacing = 3;
            phl.childForceExpandHeight = false;
            m_UI.Label(pal, "色盘", 13, UIKit.SubTextColor, 36);
            var usage = PixelTools.Usage(frames[0]);
            for (int i = 1; i < PixelFrame.MaxColors; i++)
                if (usage[i] > 0) m_UI.Swatch(pal, frames[0].palette[i], 22, () => { });

            var row = m_UI.Row(box);
            m_UI.Label(row, frames.Count > 1 ? "确定后会替换全部帧（每帧使用自己的色盘）" : "确定后替换本帧的像素和色盘", 13, UIKit.SubTextColor);
            void Close()
            {
                foreach (var t in texes) Destroy(t);
                Destroy(mask.gameObject);
            }
            m_UI.Button(row, "取消", Close, 90);
            m_UI.Button(row, "应用", () => { Close(); apply(frames); }, 90, new Color(0.55f, 0.85f, 0.55f));
        }

        class PreviewPlayer : MonoBehaviour
        {
            RawImage m_Img;
            List<Texture2D> m_Tex;
            List<int> m_Dur;
            int m_I;
            float m_T;

            public void Init(RawImage img, List<Texture2D> tex, List<int> dur)
            {
                m_Img = img;
                m_Tex = tex;
                m_Dur = dur;
            }

            void Update()
            {
                if (m_Tex == null || m_Tex.Count < 2) return;
                m_T += Time.unscaledDeltaTime * 1000f;
                if (m_T < m_Dur[m_I]) return;
                m_T = 0;
                m_I = (m_I + 1) % m_Tex.Count;
                if (m_Tex[m_I] != null) m_Img.texture = m_Tex[m_I];
            }
        }

        // ================================================================== 导出

        /// <summary>导出为 GIF 文件（每帧 16 色局部调色板，索引 0 为透明，循环播放）</summary>
        void ExportGif()
        {
            var dir = Path.Combine(Application.persistentDataPath, "Billboards");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"billboard_{DateTime.Now:yyyyMMdd_HHmmss}.gif");
            File.WriteAllBytes(path, GifCodec.Encode(m_Art));
            SetStatus("已导出 " + path);
            Debug.Log("[广告牌] 已导出 GIF → " + path);
#if UNITY_EDITOR
            UnityEditor.EditorUtility.RevealInFinder(path);
#endif
        }
    }
}
