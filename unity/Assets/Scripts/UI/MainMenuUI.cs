using MagicIsland.Core;
using UnityEngine;
using UnityEngine.UI;

namespace MagicIsland.UI
{
    /// <summary>
    /// 魔法岛主页：4 座岛入口 + 进度星数占位。
    /// 本周四个关卡先指向占位场景，第二阶段再替换成正式关卡。
    /// </summary>
    public class MainMenuUI : MonoBehaviour
    {
        [Header("界面")]
        [SerializeField] private bool buildUIInCode = true;

        private Text _sessionText;
        private Text _messageText;

        private void Start()
        {
            if (buildUIInCode) BuildUI();
            RefreshHeader();
        }

        private void RefreshHeader()
        {
            if (_sessionText == null) return;

            var participant = ParticipantManager.Instance != null ? ParticipantManager.Instance.Current : null;
            _sessionText.text = participant == null
                ? "尚未建立会话（请返回档案页填写）"
                : $"被试 {participant.ParticipantId}   会话 {participant.SessionId}";
        }

        public void EnterGame(int taskId)
        {
            bool ok = GameManager.Instance.EnterGame(taskId);
            if (!ok && _messageText != null)
            {
                _messageText.text = $"任务 {taskId} 场景还没建好，请检查 Build Settings 中的场景列表。";
                _messageText.color = UIFactory.PrimaryDark;
            }
        }

        public void EndSessionAndBack()
        {
            GameEventManager.Instance.EndSession();
            ParticipantManager.Instance.ClearCurrent();
            GameManager.Instance.GoToParticipant();
        }

        private void BuildUI()
        {
            var canvas = UIFactory.CreateCanvas("Canvas_MainMenu", false);

            // 梦幻岛地图作为整个选关界面的背景（四座小岛就是四个游戏的入口）
            var bgSprite = KidVisualFactory.LoadSprite("bg_island_map");
            if (bgSprite != null)
            {
                var bgGo = new GameObject("MenuBackground", typeof(RectTransform), typeof(UnityEngine.UI.Image));
                bgGo.transform.SetParent(canvas.transform, false);
                var bgRect = bgGo.GetComponent<RectTransform>();
                bgRect.anchorMin = Vector2.zero;
                bgRect.anchorMax = Vector2.one;
                bgRect.offsetMin = Vector2.zero;
                bgRect.offsetMax = Vector2.zero;
                var bgImg = bgGo.GetComponent<UnityEngine.UI.Image>();
                bgImg.sprite = bgSprite;
                bgImg.preserveAspect = false; // 铺满整个屏幕
                bgImg.color = Color.white;
                bgImg.raycastTarget = false;
            }
            else
            {
                UIFactory.CreateImage(canvas.transform, "Background", UIFactory.Background);
            }

            // 顶部只保留文字，不再铺半透明白底，避免把背景图虚化成一大片白块
            var header = new GameObject("Header", typeof(RectTransform));
            header.transform.SetParent(canvas.transform, false);
            var headerRt = header.GetComponent<RectTransform>();
            headerRt.anchorMin = new Vector2(0f, 1f);
            headerRt.anchorMax = new Vector2(1f, 1f);
            headerRt.pivot = new Vector2(0.5f, 1f);
            headerRt.sizeDelta = new Vector2(0f, 196f);
            headerRt.anchoredPosition = Vector2.zero;

            var title = UIFactory.CreateText(header.transform, "魔法岛", 78, TextAnchor.MiddleCenter,
                                             Color.white, false);
            title.rectTransform.sizeDelta = new Vector2(0f, 108f);
            title.rectTransform.anchoredPosition = new Vector2(0f, -22f);
            AddTextOutline(title, new Color(0.25f, 0.18f, 0.48f, 0.95f), 3f);

            _sessionText = UIFactory.CreateText(header.transform, "", 30, TextAnchor.MiddleCenter,
                                                Color.white, false);
            _sessionText.rectTransform.sizeDelta = new Vector2(0f, 60f);
            _sessionText.rectTransform.anchoredPosition = new Vector2(0f, -134f);
            AddTextOutline(_sessionText, new Color(0.15f, 0.12f, 0.32f, 0.9f), 2f);

            // 四个游戏入口：放在四座小岛图片的「正下方」，不再压在图片中央
            // 归一化坐标按背景图 1536x1024 实测：上排岛底≈0.58，下排岛底≈0.07（从底部算起）
            CreateIslandButton(canvas.transform, new Vector2(0.215f, 0.50f), "G1  睡觉星星岛", 1, 370f, 86f, 34f);
            CreateIslandButton(canvas.transform, new Vector2(0.785f, 0.51f), "G2  寻找魔法精灵", 2, 370f, 86f, 34f);
            CreateIslandButton(canvas.transform, new Vector2(0.215f, 0.04f), "G3  帮助森林伙伴", 3, 340f, 70f, 30f);
            CreateIslandButton(canvas.transform, new Vector2(0.785f, 0.04f), "G4  魔法记忆森林", 4, 340f, 70f, 30f);

            _messageText = UIFactory.CreateText(canvas.transform, "", 28, TextAnchor.MiddleCenter,
                                                UIFactory.PrimaryDark, false);
            _messageText.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            _messageText.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            _messageText.rectTransform.sizeDelta = new Vector2(1000f, 70f);
            _messageText.rectTransform.anchoredPosition = new Vector2(0f, 132f);

            // 底部返回按钮：只留文字，不要蓝紫色方框
            var endBtn = UIFactory.CreateButton(canvas.transform, "返回档案页", 92f, EndSessionAndBack, 34f);
            var endRt = endBtn.GetComponent<RectTransform>();
            endRt.anchorMin = new Vector2(0.5f, 0f);
            endRt.anchorMax = new Vector2(0.5f, 0f);
            endRt.pivot = new Vector2(0.5f, 0f);
            endRt.sizeDelta = new Vector2(560f, 92f);
            endRt.anchoredPosition = new Vector2(0f, 32f);
            var endImg = endBtn.GetComponent<UnityEngine.UI.Image>();
            if (endImg != null) endImg.color = Color.clear;              // 去掉紫色底框，保留点击区域
            endBtn.transition = Selectable.Transition.None;              // 禁止悬停/点击时把底框重新染色
            var endText = endBtn.GetComponentInChildren<Text>();
            if (endText != null) AddTextOutline(endText, new Color(0.25f, 0.18f, 0.48f, 0.95f), 3f);
        }

        /// <summary>在小岛图片下方创建可点击的游戏入口标签。</summary>
        private void CreateIslandButton(Transform parent, Vector2 anchor, string label, int taskId,
                                        float width, float height, float fontSize)
        {
            var go = new GameObject("IslandButton_" + taskId, typeof(RectTransform),
                                    typeof(UnityEngine.UI.Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(width, height);
            rt.anchoredPosition = Vector2.zero;

            var img = go.GetComponent<UnityEngine.UI.Image>();
            img.color = Color.clear; // 不要蓝紫色方框，只保留文字（Image 仅作点击热区）

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None; // 透明底在任何交互状态下都不重新染色
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.92f, 0.88f, 1f);
            colors.pressedColor = new Color(0.78f, 0.72f, 0.92f);
            colors.selectedColor = Color.white;
            btn.colors = colors;
            btn.onClick.AddListener(() => EnterGame(taskId));

            var text = UIFactory.CreateText(go.transform, label, fontSize, TextAnchor.MiddleCenter, Color.white, false);
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            AddTextOutline(text, new Color(0.25f, 0.18f, 0.48f, 0.95f), 3f); // 深色描边保证白字在亮背景上也清楚
        }

        private static void AddTextOutline(Text text, Color color, float distance)
        {
            var outline = text.gameObject.AddComponent<Outline>();
            outline.effectColor = color;
            outline.effectDistance = new Vector2(distance, -distance);
        }
    }
}
