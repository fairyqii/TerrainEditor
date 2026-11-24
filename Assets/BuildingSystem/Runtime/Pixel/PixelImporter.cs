using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Video;

namespace ModularBuilding.Pixel
{
    /// <summary>
    /// 导入：图片（PNG/JPG）、GIF、视频 → 缩放到画布尺寸并压缩到 15 色 + 透明色。
    /// 视频按“总时长 ÷ 帧数”的时间点截取画面（VideoPlayer 异步解码，用协程）。
    /// </summary>
    public static class PixelImporter
    {
        public static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg" };
        public static readonly string[] VideoExt = { ".mp4", ".mov", ".webm", ".avi", ".m4v", ".wmv", ".mpg", ".mpeg" };

        public static bool IsGif(string path) => string.Equals(Path.GetExtension(path), ".gif", StringComparison.OrdinalIgnoreCase);
        public static bool IsImage(string path) => Array.Exists(ImageExt, e => string.Equals(Path.GetExtension(path), e, StringComparison.OrdinalIgnoreCase));
        public static bool IsVideo(string path) => Array.Exists(VideoExt, e => string.Equals(Path.GetExtension(path), e, StringComparison.OrdinalIgnoreCase));

        /// <summary>读取 PNG/JPG 为 RGBA（行 0 在最下面）</summary>
        public static Color32[] LoadImage(string path, out int w, out int h)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!tex.LoadImage(File.ReadAllBytes(path))) throw new Exception("无法读取图片（仅支持 PNG / JPG）");
                w = tex.width;
                h = tex.height;
                return tex.GetPixels32();
            }
            finally
            {
                UnityEngine.Object.Destroy(tex);
            }
        }

        /// <summary>一张 RGBA 图 → 一帧（缩放到画布 + 15 色）</summary>
        public static PixelFrame ToFrame(Color32[] img, int sw, int sh, int w, int h)
        {
            var small = PixelQuantizer.Resample(img, sw, sh, w, h);
            return PixelQuantizer.Quantize(small, w, h);
        }

        /// <summary>
        /// 从 GIF 的所有帧中均匀取 count 帧（count ≤ 0 时取全部，最多 15 帧）。
        /// 每帧时长 = 原 GIF 被合并的帧时长之和，保持整体播放速度。
        /// </summary>
        public static List<PixelFrame> FromGif(string path, int w, int h, int count)
        {
            var dec = GifCodec.Decode(File.ReadAllBytes(path), out int gw, out int gh);
            if (dec.Count == 0) throw new Exception("GIF 中没有帧");
            count = count <= 0 ? dec.Count : count;
            count = Mathf.Clamp(count, 1, Mathf.Min(PixelArt.MaxFrames, dec.Count));
            int total = 0;
            foreach (var d in dec) total += d.delayMs;

            var frames = new List<PixelFrame>();
            for (int i = 0; i < count; i++)
            {
                int a = i * dec.Count / count, b = (i + 1) * dec.Count / count;
                int dur = 0;
                for (int k = a; k < b; k++) dur += dec[k].delayMs;
                var f = ToFrame(dec[a].pixels, gw, gh, w, h);
                f.durationMs = Mathf.Clamp(dur, 20, 10000);
                frames.Add(f);
            }
            return frames;
        }

        /// <summary>
        /// 视频截帧（协程）：按 时长/帧数 在每段的中点截取，结果通过 onDone 返回；出错时 onError。
        /// host 用于挂 VideoPlayer 和运行协程。
        /// </summary>
        public static IEnumerator FromVideo(MonoBehaviour host, string path, int w, int h, int count,
            Action<float> onProgress, Action<List<PixelFrame>> onDone, Action<string> onError)
        {
            count = Mathf.Clamp(count, 1, PixelArt.MaxFrames);
            var go = new GameObject("VideoImport") { hideFlags = HideFlags.HideAndDontSave };
            var vp = go.AddComponent<VideoPlayer>();
            vp.playOnAwake = false;
            vp.audioOutputMode = VideoAudioOutputMode.None;
            vp.source = VideoSource.Url;
            vp.url = "file://" + path.Replace('\\', '/');
            vp.renderMode = VideoRenderMode.APIOnly;
            vp.skipOnDrop = false;
            vp.sendFrameReadyEvents = true;

            string error = null;
            vp.errorReceived += (p, msg) => error = msg;
            bool ready = false;
            vp.prepareCompleted += p => ready = true;
            vp.Prepare();

            float timeout = Time.realtimeSinceStartup + 15f;
            while (!ready && error == null && Time.realtimeSinceStartup < timeout) yield return null;
            if (!ready)
            {
                UnityEngine.Object.Destroy(go);
                onError?.Invoke(error ?? "视频加载超时（格式可能不受支持，建议使用 H.264 编码的 MP4）");
                yield break;
            }

            double length = vp.length > 0 ? vp.length : vp.frameCount / Math.Max(1.0, vp.frameRate);
            var frames = new List<PixelFrame>();
            bool frameReady = false;
            vp.frameReady += (p, idx) => frameReady = true;
            int durMs = Mathf.Clamp(Mathf.RoundToInt((float)(length * 1000 / count)), 20, 10000);
            var rt = new RenderTexture((int)Math.Max(1, vp.width), (int)Math.Max(1, vp.height), 0, RenderTextureFormat.ARGB32);
            var read = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);

            for (int i = 0; i < count; i++)
            {
                double t = length * (i + 0.5) / count;
                frameReady = false;
                vp.time = t;
                vp.Play();
                float wait = Time.realtimeSinceStartup + 5f;
                while (!frameReady && error == null && Time.realtimeSinceStartup < wait) yield return null;
                vp.Pause();
                if (error != null) break;

                Graphics.Blit(vp.texture, rt);
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                read.Apply(false);
                RenderTexture.active = prev;
                var f = ToFrame(read.GetPixels32(), rt.width, rt.height, w, h);
                f.durationMs = durMs;
                frames.Add(f);
                onProgress?.Invoke((i + 1f) / count);
                yield return null;
            }

            UnityEngine.Object.Destroy(read);
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            UnityEngine.Object.Destroy(go);
            if (frames.Count == 0) onError?.Invoke(error ?? "没有截取到画面");
            else onDone?.Invoke(frames);
        }
    }
}
