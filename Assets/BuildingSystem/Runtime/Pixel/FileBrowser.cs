using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace ModularBuilding.Pixel
{
    /// <summary>
    /// 选择本地文件：编辑器中用系统对话框；打包后用一个简单的 UGUI 文件浏览器（盘符、上一级、文件夹、按扩展名过滤）。
    /// </summary>
    public class FileBrowser : MonoBehaviour
    {
        UIKit m_UI;
        RectTransform m_List;
        Text m_PathLabel;
        string m_Dir;
        string[] m_Ext;
        Action<string> m_OnPick;

        public static void Pick(UIKit ui, RectTransform canvas, string title, string[] extensions, Action<string> onPick)
        {
#if UNITY_EDITOR
            var filter = string.Join(",", extensions.Select(e => e.TrimStart('.')));
            var p = UnityEditor.EditorUtility.OpenFilePanelWithFilters(title, LastDir, new[] { title, filter });
            if (!string.IsNullOrEmpty(p))
            {
                LastDir = Path.GetDirectoryName(p);
                onPick(p);
            }
#else
            var go = new GameObject("FileBrowser", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(canvas, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            go.GetComponent<Image>().color = new Color(0, 0, 0, 0.6f);
            var fb = go.AddComponent<FileBrowser>();
            fb.Init(ui, title, extensions, onPick);
#endif
        }

        static string LastDir
        {
            get => PlayerPrefs.GetString("PixelFileBrowser.Dir", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            set => PlayerPrefs.SetString("PixelFileBrowser.Dir", value);
        }

        void Init(UIKit ui, string title, string[] ext, Action<string> onPick)
        {
            m_UI = ui;
            m_Ext = ext;
            m_OnPick = onPick;
            m_Dir = Directory.Exists(LastDir) ? LastDir : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

            var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(transform, false);
            var prt = (RectTransform)panel.transform;
            prt.anchorMin = prt.anchorMax = new Vector2(0.5f, 0.5f);
            prt.sizeDelta = new Vector2(760, 620);
            panel.GetComponent<Image>().color = UIKit.PanelColor;
            var vl = panel.AddComponent<VerticalLayoutGroup>();
            vl.padding = new RectOffset(14, 14, 12, 12);
            vl.spacing = 6;
            vl.childControlWidth = vl.childControlHeight = true;
            vl.childForceExpandHeight = false;

            m_UI.Label(prt, $"<b>{title}</b>（{string.Join(" ", ext)}）", 18, Color.white);
            var row = m_UI.Row(prt);
            m_UI.Button(row, "上一级", Up, 70);
            foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady))
            {
                var root = d.RootDirectory.FullName;
                m_UI.Button(row, root.TrimEnd('\\', '/'), () => Open(root), 50);
            }
            m_PathLabel = m_UI.Label(prt, "", 13, UIKit.SubTextColor);

            var listHost = new GameObject("List", typeof(RectTransform));
            listHost.transform.SetParent(prt, false);
            var le = listHost.AddComponent<LayoutElement>();
            le.flexibleHeight = 1;
            le.minHeight = 400;
            m_List = m_UI.SidePanel((RectTransform)listHost.transform, 0, true);
            var srt = (RectTransform)m_List.parent.parent;
            srt.anchorMin = Vector2.zero;
            srt.anchorMax = Vector2.one;
            srt.offsetMin = srt.offsetMax = Vector2.zero;

            row = m_UI.Row(prt);
            m_UI.Space(row, 1).GetComponent<LayoutElement>().flexibleWidth = 1;
            m_UI.Button(row, "取消", () => Destroy(gameObject), 90);
            Open(m_Dir);
        }

        void Up()
        {
            var p = Directory.GetParent(m_Dir);
            if (p != null) Open(p.FullName);
        }

        void Open(string dir)
        {
            if (!Directory.Exists(dir)) return;
            m_Dir = dir;
            m_PathLabel.text = dir;
            UIKit.Clear(m_List);
            try
            {
                foreach (var d in Directory.GetDirectories(dir).OrderBy(x => x))
                {
                    if ((new DirectoryInfo(d).Attributes & FileAttributes.Hidden) != 0) continue;
                    var path = d;
                    m_UI.Button(m_List, "📁 " + Path.GetFileName(d), () => Open(path)).GetComponentInChildren<Text>().alignment = TextAnchor.MiddleLeft;
                }
                foreach (var f in Directory.GetFiles(dir).Where(f => m_Ext.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase))).OrderBy(x => x))
                {
                    var path = f;
                    var b = m_UI.Button(m_List, Path.GetFileName(f), () =>
                    {
                        LastDir = m_Dir;
                        Destroy(gameObject);
                        m_OnPick(path);
                    }, -1, new Color(0.75f, 0.85f, 1f));
                    b.GetComponentInChildren<Text>().alignment = TextAnchor.MiddleLeft;
                }
            }
            catch (Exception e)
            {
                m_UI.Label(m_List, "无法访问：" + e.Message, 13, UIKit.ErrorColor);
            }
        }
    }
}
