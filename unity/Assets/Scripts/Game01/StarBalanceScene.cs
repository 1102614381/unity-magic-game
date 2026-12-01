using MagicIsland.Core;
using MagicIsland.IMU;
using MagicIsland.UI;
using UnityEngine;
using UnityEngine.UI;

namespace MagicIsland.Game01
{
    /// <summary>
    /// G1 星星平衡岛 V3（低龄儿童版·深夜睡觉主题）：
    /// 判定/事件与 V1.1 完全一致；视觉改为 2D 深夜星空 + 睡帽星星 + 白云站点。
    /// 2D 精灵统一用 SpriteRenderer 且 rotation=identity（正面朝相机，绝不倒置）。
    /// 场景里只需一个空物体挂本脚本。
    /// </summary>
    public class StarBalanceScene : MonoBehaviour
    {
        [Header("判定（勿改，与数据表一致）")]
        [SerializeField] private float targetRadius = 1.5f;
        [SerializeField] private float holdSeconds = 2f;
        [SerializeField] private float playAreaHalf = 9f;
        [SerializeField] private int trialCount = 3;

        [Header("输入映射")]
        [SerializeField] private float forceScale = 14f;
        [SerializeField] private float maxSpeed = 3.5f;
        [Tooltip("真机方向相反时勾选调整")]
        [SerializeField] private bool invertRollForce;
        [SerializeField] private bool invertPitchForce;
        [Tooltip("方向键助力量（等效倾斜角），IMU 连接时也叠加生效")]
        [SerializeField] private float keyboardAssistDegrees = 25f;

        [Header("低龄儿童版选项")]
        [SerializeField] private bool enableVoice = true;
        [SerializeField] private bool showDebugInEditor = true;

        [Header("星星自己动（增加难度）")]
        [Tooltip("勾选后星星会持续飘动，需要不断修正才能停在云朵里")]
        [SerializeField] private bool enableDrift = true;
        [SerializeField] private float driftForce = 30f;
        [Tooltip("偶尔来一阵更强的扰动，倍数乘在 driftForce 上")]
        [SerializeField] private float driftGustMultiplier = 2f;
        [SerializeField, Range(0f, 1f)] private float driftGustChance = 0.25f;
        [Tooltip("多久换一次飘动方向（秒）")]
        [SerializeField] private float driftChangeSeconds = 1.4f;
        [Tooltip("靠近或进入云朵时扰动衰减到这个比例，方便停靠")]
        [SerializeField, Range(0f, 1f)] private float dockAssist = 0.2f;
        [Tooltip("星星超出场地时拉回来并反弹")]
        [SerializeField] private bool clampToPlayArea = true;

        [Header("轨道玩法（保卫萝卜式白云路 + 三转角星星）")]
        [Tooltip("开启后星星必须沿白云小路走，不能脱离轨道；关闭则回到原来的自由滚动态")]
        [SerializeField] private bool enableTrack = true;
        [Tooltip("白云小路的基础半宽（每回合略微变窄，形成难度递增）")]
        [SerializeField] private float trackHalfWidth = 1.7f;
        [Tooltip("每回合把轨道半宽缩小一点")]
        [SerializeField] private float trackNarrowPerTrial = 0.18f;
        [Tooltip("转角处星星的收集半径")]
        [SerializeField] private float starPickupRadius = 1.25f;
        [Tooltip("云块密铺间距（越小越连贯）")]
        [SerializeField] private float cloudTileStep = 0.9f;

        private Rigidbody _ball;
        private Transform _ring;
        private Transform _ringVisual;
        private Transform _ballVisual;
        private Text _hud;
        private Text _result;
        private Image _medal;
        private GameObject _holdCard;
        private Image _holdFill;
        private GameObject _successPlate;

        private Vector3 _ringCenter;
        private bool _inTarget;
        private bool _enteredOnce;
        private float _holdTimer;
        private int _outOfTargetCount;
        private float _trialStartTime;
        private int _trialIndex;
        private bool _trialDone;
        private bool _allDone;
        private float _celebrateTimer;

        private Vector2 _driftDir;
        private float _driftNextChange;
        private float _driftGustUntil;

        // ---------- 轨道玩法 ----------
        private GameObject _trackRoot;                 // 轨道视觉根节点（每轮换路径时重建）
        private Vector2[] _path;                       // 轨道路径点（XZ 平面）
        private float[] _pathCumLen;                   // 各点累计长度，用于沿路径插值
        private float _pathTotalLen;
        private GameObject[] _bonusStars;              // 转弯处的加分星星
        private bool[] _bonusTaken;
        private int _bonusTotal;
        private int _bonusCollected;
        private Text _scoreText;                       // 右上角分数显示
        private float _pathProgress;                   // 当前球在轨道上的进度（0..1）
        private int _offTrackCount;                    // 硬约束后恒为 0，仅为兼容 CSV extra 字段
        private float _currentHalfWidth;               // 本回合轨道半宽（逐回合变窄）

        private void Start()
        {
            BuildWorld();
            BuildHud();
            StartTrial(0);
        }

        private void BuildWorld()
        {
            var cam = Camera.main;
            if (cam == null)
            {
                var camGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
                cam = camGo.GetComponent<Camera>();
            }
            // 2D 俯视：相机正对 XZ 平面，夜空贴图作为底图
            cam.transform.position = new Vector3(0f, 18f, 0f);
            cam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            cam.orthographic = true;
            cam.orthographicSize = 11f;
            cam.farClipPlane = 200f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.03f, 0.04f, 0.11f);

            // 深夜星空底图：Unity 的 Plane 默认就水平（法线朝上），切勿旋转，否则会竖起来
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "NightSkyGround";
            ground.transform.localScale = new Vector3(2.4f, 1f, 2.4f); // 24 x 24
            var groundRenderer = ground.GetComponent<Renderer>();
            var nightTex = Resources.Load<Texture2D>("Art/bg_night_sky");
            var groundMat = MakeUnlit(nightTex != null ? Color.white : new Color(0.04f, 0.05f, 0.13f));
            if (nightTex != null) groundMat.mainTexture = nightTex;
            groundRenderer.material = groundMat;
            Destroy(ground.GetComponent<Collider>());

            // 球：保留物理球体（不可见），视觉用睡帽星星，直径约 1.4 世界单位
            var ballGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ballGo.name = "StarBall";
            ballGo.transform.position = new Vector3(0f, 0.5f, 0f);
            ballGo.transform.localScale = Vector3.one;
            ballGo.GetComponent<Renderer>().enabled = false;
            _ball = ballGo.AddComponent<Rigidbody>();
            _ball.mass = 1f;
            _ball.drag = 2.6f;
            _ball.angularDrag = 3f;
            _ball.constraints = RigidbodyConstraints.FreezePositionY | RigidbodyConstraints.FreezeRotation;

            // 关键：精灵正对相机且正立。法线朝相机(+Y)，图片上方对齐相机的 up 方向。
            // 用 LookRotation(cam.forward 的反方向, cam.up) 保证绝不倒置。
            Quaternion faceCam = Quaternion.LookRotation(-cam.transform.forward, cam.transform.up);
            _cachedFaceCam = faceCam;

            var starSprite = KidVisualFactory.LoadSprite("star_sleepy");
            if (starSprite == null) starSprite = KidVisualFactory.LoadSprite("prop_star_ball");
            var ballVisualGo = new GameObject("StarBallVisual");
            ballVisualGo.transform.SetParent(ballGo.transform, false);
            ballVisualGo.transform.localPosition = new Vector3(0f, 0.1f, 0f);
            ballVisualGo.transform.rotation = faceCam;
            ballVisualGo.transform.localScale = Vector3.one * 1.4f;
            var ballSr = ballVisualGo.AddComponent<SpriteRenderer>();
            ballSr.sprite = starSprite;
            ballSr.sortingOrder = 10;
            if (starSprite == null)
            {
                ballGo.GetComponent<Renderer>().enabled = true;
                ballGo.GetComponent<Renderer>().material = MakeUnlit(KidVisualFactory.CandyYellow);
            }
            _ballVisual = ballVisualGo.transform;

            // 目标站点：白色云朵（下方判定圆柱沿用，视觉云朵比原黄圈更小更柔和）
            var ringGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ringGo.name = "TargetRing";
            Destroy(ringGo.GetComponent<Collider>());
            ringGo.transform.localScale = new Vector3(targetRadius * 2f, 0.02f, targetRadius * 2f);
            ringGo.GetComponent<Renderer>().enabled = false;
            _ring = ringGo.transform;

            // 终点视觉：云朵上的星星小屋。独立于判定圆柱，避免继承它的扁平缩放导致大小失控。
            var ringVisualGo = new GameObject("StarHouseVisual");
            ringVisualGo.transform.position = new Vector3(0f, 0.12f, 0f);
            ringVisualGo.transform.rotation = faceCam;
            ringVisualGo.transform.localScale = Vector3.one * 3.6f;
            var ringSr = ringVisualGo.AddComponent<SpriteRenderer>();
            var houseSprite = KidVisualFactory.LoadSprite("star_house");
            ringSr.sprite = houseSprite != null ? houseSprite : KidVisualFactory.LoadSprite("cloud_station");
            ringSr.sortingOrder = 5;
            _ringVisual = ringVisualGo.transform;

            // 装饰：几颗小星星散落，营造夜空氛围（尺寸小，不遮挡玩法）
            AddFlatSprite(faceCam, new Vector3(-8f, 0f, -4f), "icon_star_medal", 0.7f, 2);
            AddFlatSprite(faceCam, new Vector3(8f, 0f, 3f), "icon_star_medal", 0.6f, 2);
            AddFlatSprite(faceCam, new Vector3(-6f, 0f, 7f), "icon_star_medal", 0.5f, 2);
            AddFlatSprite(faceCam, new Vector3(7f, 0f, -8f), "icon_star_medal", 0.55f, 2);

            // 参考图风格：远处漂浮几朵柔和白云，营造云海夜空（在铁轨之下，不遮挡玩法）
            var floatCloud = KidVisualFactory.LoadSprite("cloud_float");
            if (floatCloud != null)
            {
                AddCloudDeco(faceCam, floatCloud, new Vector3(-8.5f, 0f, 6.5f), 3.4f);
                AddCloudDeco(faceCam, floatCloud, new Vector3(8.5f, 0f, -6.5f), 3.8f);
                AddCloudDeco(faceCam, floatCloud, new Vector3(8f, 0f, 8f), 2.9f);
            }
        }

        private void AddCloudDeco(Quaternion rot, Sprite sprite, Vector3 pos, float size)
        {
            var go = new GameObject("FloatCloud");
            go.transform.position = pos + Vector3.up * 0.05f;
            go.transform.rotation = rot;
            go.transform.localScale = new Vector3(size * 1.7f, size, 1f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.color = new Color(1f, 1f, 1f, 0.5f);
            sr.sortingOrder = 1;
        }

        private void AddFlatSprite(Quaternion rot, Vector3 pos, string spriteName, float size, int order)
        {
            var go = new GameObject("Deco_" + spriteName);
            go.transform.position = pos + Vector3.up * 0.12f;
            go.transform.rotation = rot; // 正对相机且正立
            go.transform.localScale = Vector3.one * size;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = KidVisualFactory.LoadSprite(spriteName);
            sr.color = new Color(1f, 1f, 1f, 0.95f);
            sr.sortingOrder = order;
        }

        // ============ 轨道玩法：路径生成 / 视觉 / 判定 ============

        /// <summary>
        /// 每次都随机生成一条恰好 3 个直角转弯的白云轨道：
        /// 起点(左侧) → 右 → 上下 → 左 → 上下(云朵终点)。
        /// 3 个中间折点正好放 3 颗静止加分星星；所有点都落在场地内。
        /// </summary>
        private Vector2[] BuildRandomPath()
        {
            const float xMin = -7f, xMax = 6.5f, yMin = -5.5f, yMax = 5.5f;

            float y0 = Random.Range(-3.5f, 3.5f);
            Vector2 p0 = new Vector2(xMin, y0);                       // 起点：玩家从这里出发

            float x1 = Random.Range(2.5f, xMax);
            Vector2 p1 = new Vector2(x1, y0);                         // 转角 1

            // 转角 2：往与起点相反的方向折，保证这一段有足够长度
            float y2 = y0 >= 0f ? Random.Range(yMin, -1.8f) : Random.Range(1.8f, yMax);
            Vector2 p2 = new Vector2(x1, y2);                         // 转角 2

            float x3 = Random.Range(xMin + 0.5f, -1.5f);
            Vector2 p3 = new Vector2(x3, y2);                         // 转角 3

            float y4 = y2 >= 0f ? Random.Range(yMin, -1.5f) : Random.Range(1.5f, yMax);
            Vector2 p4 = new Vector2(x3, y4);                         // 终点：云朵在这里

            return new[] { p0, p1, p2, p3, p4 };
        }

        /// <summary>根据随机路径重建白云轨道（云块密铺成实体小路 + 3 颗静止转角星星）与累计长度表。</summary>
        private void RebuildTrack(Quaternion faceCam)
        {
            if (_path == null || _path.Length < 2) return;

            // 清理上一条轨道
            if (_trackRoot != null) Destroy(_trackRoot);
            _trackRoot = new GameObject("CloudTrackPath");
            // 关键：父节点保持 identity。路径点是世界 XZ 坐标，若父节点带 faceCam 旋转，
            // 子节点的 localPosition 会被旋转 → 云路整体镜像错位（之前发光点版本的 bug）。
            _trackRoot.transform.rotation = Quaternion.identity;

            // 累计长度表
            _pathCumLen = new float[_path.Length];
            _pathTotalLen = 0f;
            for (int i = 0; i < _path.Length; i++)
            {
                _pathCumLen[i] = _pathTotalLen;
                if (i < _path.Length - 1) _pathTotalLen += Vector2.Distance(_path[i], _path[i + 1]);
            }

            // 沿路径密铺发光金色铁轨（星光大道）：每块按路径切线方向旋转，连成一条弯曲铁轨
            var railSprite = KidVisualFactory.LoadSprite("rail_gold");
            if (railSprite == null) railSprite = KidVisualFactory.LoadSprite("cloud_path");
            float roadWidth = _currentHalfWidth * 2f;
            float step = Mathf.Max(0.35f, cloudTileStep);
            int index = 0;
            for (float d = 0f; d <= _pathTotalLen; d += step)
            {
                Vector2 p = PointOnPath(d);
                Vector2 tan = TangentOnPath(d);
                // faceCam 平面里：局部 X 对应世界 -X，局部 Y 对应世界 +Z
                float angle = Mathf.Atan2(tan.y, -tan.x) * Mathf.Rad2Deg;
                var tile = new GameObject("RailTile_" + index++);
                tile.transform.SetParent(_trackRoot.transform, false);
                tile.transform.localPosition = new Vector3(p.x, 0.08f, p.y);
                tile.transform.rotation = faceCam * Quaternion.Euler(0f, 0f, angle);
                tile.transform.localScale = new Vector3(step * 1.35f, roadWidth * 0.62f, 1f);
                var sr = tile.AddComponent<SpriteRenderer>();
                sr.sprite = railSprite;
                sr.color = Color.white;
                sr.sortingOrder = 2;                                     // 夜空地面之上、球之下
            }

            // 三个转角各放一颗静止加分星星（位置固定不移动，只做原地自转发光）
            var starSprite = KidVisualFactory.LoadSprite("icon_star_medal");
            int turns = Mathf.Max(0, _path.Length - 2);                 // 5 个点 → 恰好 3 个中间转角
            _bonusStars = new GameObject[turns];
            _bonusTaken = new bool[turns];
            _bonusTotal = turns;
            _bonusCollected = 0;
            for (int i = 1; i < _path.Length - 1; i++)
            {
                var go = new GameObject("BonusStar_" + i);
                go.transform.SetParent(_trackRoot.transform, false);
                go.transform.localPosition = new Vector3(_path[i].x, 0.35f, _path[i].y);
                go.transform.rotation = faceCam;                         // 正对相机
                go.transform.localScale = Vector3.one * 1.15f;
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = starSprite;
                sr.sortingOrder = 9;
                go.AddComponent<KidSpin>().degreesPerSecond = 60f;       // 绕局部 Z 自转 = 屏幕内原地转
                _bonusStars[i - 1] = go;
                _bonusTaken[i - 1] = false;
            }
        }

        /// <summary>路径上累计距离 d 处的位置（XZ）。</summary>
        private Vector2 PointOnPath(float d)
        {
            d = Mathf.Clamp(d, 0f, _pathTotalLen);
            for (int i = 0; i < _path.Length - 1; i++)
            {
                float segLen = _pathCumLen[i + 1] - _pathCumLen[i];
                if (d <= _pathCumLen[i + 1] || i == _path.Length - 2)
                {
                    float t = segLen <= 0.0001f ? 0f : Mathf.Clamp01((d - _pathCumLen[i]) / segLen);
                    return Vector2.Lerp(_path[i], _path[i + 1], t);
                }
            }
            return _path[_path.Length - 1];
        }

        /// <summary>路径上累计距离 d 处的切线方向（世界 XZ），用于让铁轨顺着弯道转。</summary>
        private Vector2 TangentOnPath(float d)
        {
            d = Mathf.Clamp(d, 0f, _pathTotalLen);
            for (int i = 0; i < _path.Length - 1; i++)
            {
                if (d <= _pathCumLen[i + 1] || i == _path.Length - 2)
                {
                    Vector2 dir = _path[i + 1] - _path[i];
                    return dir.sqrMagnitude <= 0.0001f ? Vector2.right : dir.normalized;
                }
            }
            return Vector2.right;
        }

        /// <summary>求点到整条折线的最近点，返回 (最近点, 最近距离)。</summary>
        private Vector2 ClosestOnPath(Vector2 p, out float dist)
        {
            Vector2 best = _path[0];
            dist = float.MaxValue;
            for (int i = 0; i < _path.Length - 1; i++)
            {
                Vector2 a = _path[i], b = _path[i + 1];
                Vector2 ab = b - a;
                float len2 = ab.sqrMagnitude;
                float t = len2 <= 0.0001f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
                Vector2 proj = a + ab * t;
                float d = Vector2.Distance(p, proj);
                if (d < dist) { dist = d; best = proj; }
            }
            return best;
        }

        private static Material MakeUnlit(Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Texture");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Standard");
            var mat = new Material(shader);
            mat.color = color;
            return mat;
        }

        private void BuildHud()
        {
            var canvas = UIFactory.CreateCanvas("Canvas_G1", false);

            var starIcon = KidVisualFactory.LoadSprite("icon_star_medal");
            KidVisualFactory.CreateSpriteImage(canvas.transform, starIcon, 70f, 70f,
                                               new Vector2(0.5f, 1f), new Vector2(0f, -56f), "TitleStar");
            var title = UIFactory.CreateText(canvas.transform, "睡觉星星岛", 38, TextAnchor.UpperCenter,
                                             Color.white, false);
            var titleRt = title.rectTransform;
            titleRt.anchorMin = new Vector2(0.5f, 1f);
            titleRt.anchorMax = new Vector2(0.5f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.sizeDelta = new Vector2(400f, 66f);
            titleRt.anchoredPosition = new Vector2(0f, -104f);

            // 玩法提示：只保留魔法棒图片，单独挂在画面最左上角（无方块底色、无文字）
            var wandIcon = KidVisualFactory.LoadSprite("wand_magic");
            KidVisualFactory.CreateSpriteImage(canvas.transform, wandIcon, 120f, 120f,
                                               new Vector2(0f, 1f), new Vector2(82f, -82f),
                                               "WandHintIcon");

            // 右上角分数：吃到转弯星星时更新（★ 2/3）
            _scoreText = UIFactory.CreateText(canvas.transform, string.Empty, 38, TextAnchor.MiddleRight,
                                              KidVisualFactory.CandyYellow, false);
            var scoreRt = _scoreText.rectTransform;
            scoreRt.anchorMin = new Vector2(1f, 1f);
            scoreRt.anchorMax = new Vector2(1f, 1f);
            scoreRt.pivot = new Vector2(1f, 1f);
            scoreRt.sizeDelta = new Vector2(300f, 90f);
            scoreRt.anchoredPosition = new Vector2(-34f, -40f);
            _scoreText.gameObject.AddComponent<Outline>().effectColor = new Color(0.12f, 0.08f, 0.30f, 1f);
            _scoreText.gameObject.SetActive(enableTrack);

            // 停留终点时显示的白色提示框：圆润白底 + "回家中"，底部一条细进度条
            _holdCard = new GameObject("HoldCard", typeof(RectTransform), typeof(Image));
            _holdCard.transform.SetParent(canvas.transform, false);
            var holdBg = _holdCard.GetComponent<Image>();
            holdBg.color = new Color(1f, 1f, 1f, 0.95f);
            holdBg.raycastTarget = false;
            var hbRt = _holdCard.GetComponent<RectTransform>();
            hbRt.anchorMin = new Vector2(0.5f, 0.5f);
            hbRt.anchorMax = new Vector2(0.5f, 0.5f);
            hbRt.sizeDelta = new Vector2(320f, 108f);
            hbRt.anchoredPosition = new Vector2(0f, -180f);

            var holdText = UIFactory.CreateText(_holdCard.transform, "回家中", 50, TextAnchor.MiddleCenter,
                                                new Color(0.36f, 0.24f, 0.55f), false);
            var htRt = holdText.rectTransform;
            htRt.anchorMin = Vector2.zero;
            htRt.anchorMax = Vector2.one;
            htRt.offsetMin = new Vector2(0f, 16f);
            htRt.offsetMax = new Vector2(0f, -6f);

            var fillGo = new GameObject("HoldBarFill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(_holdCard.transform, false);
            _holdFill = fillGo.GetComponent<Image>();
            _holdFill.color = new Color(1f, 0.76f, 0.28f);
            _holdFill.raycastTarget = false;
            var fillRt = _holdFill.rectTransform;
            fillRt.anchorMin = new Vector2(0.05f, 0.08f);
            fillRt.anchorMax = new Vector2(0.95f, 0.08f);
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = new Vector2(0f, 10f);
            _holdFill.type = Image.Type.Filled;
            _holdFill.fillMethod = Image.FillMethod.Horizontal;
            _holdFill.fillAmount = 0f;
            _holdCard.SetActive(false);

            // 成功时旋转的星星：放在界面中央底部
            _medal = KidVisualFactory.CreateSpriteImage(canvas.transform, starIcon, 180f, 180f,
                                                        new Vector2(0.5f, 0f), new Vector2(0f, 110f), "Medal");
            _medal.gameObject.AddComponent<KidSpin>().degreesPerSecond = 50f;
            _medal.gameObject.SetActive(false);

            _result = UIFactory.CreateText(canvas.transform, string.Empty, 64, TextAnchor.MiddleCenter,
                                           Color.white, false);
            // 与底部奖励星星贴在一起：星星中心 y=110、半高 90，文字底边放在 y=210 上方一点
            var resultRect = _result.rectTransform;
            resultRect.anchorMin = new Vector2(0.5f, 0f);
            resultRect.anchorMax = new Vector2(0.5f, 0f);
            resultRect.pivot = new Vector2(0.5f, 0.5f);
            resultRect.sizeDelta = new Vector2(1100f, 100f);
            resultRect.anchoredPosition = new Vector2(0f, 260f);
            // 深色描边 + 半透明底板：白字压在白云上时也清楚，视觉上稳稳盖在云朵之上
            var resultOutline = _result.gameObject.AddComponent<Outline>();
            resultOutline.effectColor = new Color(0.12f, 0.08f, 0.30f, 1f);
            resultOutline.effectDistance = new Vector2(4f, -4f);
            var plateGo = new GameObject("SuccessTextPlate", typeof(RectTransform), typeof(Image));
            plateGo.transform.SetParent(canvas.transform, false);
            var plateRt = plateGo.GetComponent<RectTransform>();
            plateRt.anchorMin = new Vector2(0.5f, 0f);
            plateRt.anchorMax = new Vector2(0.5f, 0f);
            plateRt.pivot = new Vector2(0.5f, 0.5f);
            plateRt.sizeDelta = new Vector2(1120f, 112f);
            plateRt.anchoredPosition = new Vector2(0f, 260f);
            var plateImg = plateGo.GetComponent<Image>();
            plateImg.color = new Color(0.10f, 0.07f, 0.26f, 0.62f);
            plateImg.raycastTarget = false;
            plateGo.transform.SetAsFirstSibling();
            _successPlate = plateGo;
            _successPlate.SetActive(false);
            // 过关奖励始终盖在最上层
            _medal.transform.SetAsLastSibling();
            _result.transform.SetAsLastSibling();

            _hud = UIFactory.CreateText(canvas.transform, string.Empty, 22, TextAnchor.LowerLeft,
                                        new Color(0.9f, 0.9f, 1f, 0.6f), false);
            var hudRect = _hud.rectTransform;
            hudRect.anchorMin = Vector2.zero;
            hudRect.anchorMax = Vector2.zero;
            hudRect.pivot = Vector2.zero;
            hudRect.anchoredPosition = new Vector2(16f, 12f);
            hudRect.sizeDelta = new Vector2(700f, 120f);
#if !UNITY_EDITOR
            _hud.gameObject.SetActive(false);
#else
            _hud.gameObject.SetActive(showDebugInEditor);
#endif
        }

        private void StartTrial(int index)
        {
            _trialIndex = index;
            _trialDone = false;
            _allDone = false;
            _inTarget = false;
            _enteredOnce = false;
            _holdTimer = 0f;
            _outOfTargetCount = 0;
            _celebrateTimer = 0f;
            _driftDir = Vector2.zero;
            _driftNextChange = 0f;
            _driftGustUntil = 0f;
            _trialStartTime = Time.realtimeSinceStartup;

            Quaternion faceCam = _cachedFaceCam;

            if (enableTrack)
            {
                // 每次都随机生成一条三转弯白云轨道；路随回合略微变窄，增加难度
                _currentHalfWidth = Mathf.Max(0.9f, trackHalfWidth - trackNarrowPerTrial * index);
                _path = BuildRandomPath();
                RebuildTrack(faceCam);
                Vector2 start = _path[0];
                Vector2 end = _path[_path.Length - 1];
                _ringCenter = new Vector3(end.x, 0.05f, end.y);
                _ring.position = _ringCenter;
                _ringVisual.position = _ringCenter + Vector3.up * 0.12f;
                _pathProgress = 0f;
                _offTrackCount = 0;
                _ball.velocity = Vector3.zero;
                _ball.transform.position = new Vector3(start.x, 0.5f, start.y);
                if (_scoreText != null)
                {
                    _scoreText.text = $"★ 0/{_bonusTotal}";
                    _scoreText.gameObject.SetActive(true);
                }
            }
            else
            {
                float angle = Random.Range(0f, Mathf.PI * 2f);
                float dist = Random.Range(3.5f, playAreaHalf * 0.7f);
                _ringCenter = new Vector3(Mathf.Sin(angle) * dist, 0.05f, Mathf.Cos(angle) * dist);
                _ring.position = _ringCenter;
                _ringVisual.position = _ringCenter + Vector3.up * 0.12f;
                _ball.velocity = Vector3.zero;
                _ball.transform.position = new Vector3(0f, 0.5f, 0f);
            }

            _medal.gameObject.SetActive(false);
            _holdCard.SetActive(false);
            _result.text = index == 0 ? string.Empty : "再来一次";
            _successPlate.SetActive(_trialIndex > 0);
            if (index > 0 && enableVoice) KidVisualFactory.Speak("再来一次");

            var events = GameEventManager.Instance;
            if (events != null)
            {
                events.TrialId = $"{events.TaskId}_T{index + 1}_{System.DateTime.Now:HHmmss}";
                events.Log(GameEvents.TargetShow, targetId: $"Ring_T{index + 1}");
            }

            if (index == 0 && enableVoice)
                KidVisualFactory.Speak(enableTrack ? "沿着亮亮的星光铁轨走，收集三颗星星，回云朵上的家" : "把星星送到云朵上睡觉觉");
        }

        private void FixedUpdate()
        {
            if (_ball == null || _allDone || _trialDone)
            {
                if (_ball != null && _trialDone) _ball.velocity = Vector3.zero;
                return;
            }
            Vector3 force = ReadForce();
            if (enableDrift) force += DriftForce();
            _ball.AddForce(force);
            if (_ball.velocity.magnitude > maxSpeed)
                _ball.velocity = _ball.velocity.normalized * maxSpeed;
            // 严格约束：施加完力后立即把星星限制在白云路内，绝不脱轨
            if (enableTrack) ConstrainToTrack();
            if (clampToPlayArea) ClampToPlayArea();
        }

        /// <summary>
        /// 严格轨道约束：把星星位置投影回白云小路内部，并消除朝路外的速度分量。
        /// 玩家只能沿云路移动，无法脱离轨道；飘动力表现为把星星往路边拽，需要不断修正。
        /// </summary>
        private void ConstrainToTrack()
        {
            if (_path == null || _path.Length < 2) return;
            var p = new Vector2(_ball.transform.position.x, _ball.transform.position.z);
            float dist;
            Vector2 center = ClosestOnPath(p, out dist);

            // 星星视觉半宽约 0.7，中心限制在云路内侧，保证星星不会压出云道边缘
            float limit = Mathf.Max(0.35f, _currentHalfWidth - 0.7f);
            if (dist <= limit) return;

            Vector2 outward = (p - center).normalized;
            Vector2 fixedPos = center + outward * limit;
            _ball.transform.position = new Vector3(fixedPos.x, _ball.transform.position.y, fixedPos.y);

            // 去掉朝路外的速度分量，保留沿路/朝内的分量 → 玩家仍可沿云路前进和转弯
            Vector3 v = _ball.velocity;
            Vector2 v2 = new Vector2(v.x, v.z);
            float outSpeed = Vector2.Dot(v2, outward);
            if (outSpeed > 0f) v2 -= outward * outSpeed;
            _ball.velocity = new Vector3(v2.x, 0f, v2.y);
        }

        /// <summary>
        /// 轨道玩法每帧更新：① 计算进度；② 经过转角时吃掉加分星星。
        /// 严格约束由 ConstrainToTrack 在 FixedUpdate 中完成，不会再出轨。
        /// </summary>
        private void UpdateTrackPlay(GameEventManager events)
        {
            if (_path == null || _path.Length < 2) return;
            var p = new Vector2(_ball.transform.position.x, _ball.transform.position.z);

            // 进度：用最近点在整个路径上的累计长度近似
            float dist;
            Vector2 closest = ClosestOnPath(p, out dist);
            float bestD = float.MaxValue;
            float cumAt = 0f;
            for (int i = 0; i < _path.Length - 1; i++)
            {
                float segLen = _pathCumLen[i + 1] - _pathCumLen[i];
                Vector2 ab = _path[i + 1] - _path[i];
                float t = ab.sqrMagnitude <= 0.0001f ? 0f : Mathf.Clamp01(Vector2.Dot(closest - _path[i], ab) / ab.sqrMagnitude);
                float d = Vector2.Distance(closest, _path[i] + ab * t);
                if (d < bestD) { bestD = d; cumAt = _pathCumLen[i] + segLen * t; }
            }
            _pathProgress = _pathTotalLen <= 0.0001f ? 0f : Mathf.Clamp01(cumAt / _pathTotalLen);

            // 收集转弯星星
            if (_bonusStars != null)
            {
                for (int i = 0; i < _bonusStars.Length; i++)
                {
                    if (_bonusTaken[i] || _bonusStars[i] == null) continue;
                    Vector2 starPos = _path[i + 1]; // 转弯折点与视觉星星一一对应
                    if (Vector2.Distance(p, starPos) <= starPickupRadius)
                    {
                        _bonusTaken[i] = true;
                        _bonusCollected++;
                        Destroy(_bonusStars[i]);
                        if (_scoreText != null) _scoreText.text = $"★ {_bonusCollected}/{_bonusTotal}";
                        if (events != null)
                            events.Log(GameEvents.ActionEnd, targetId: $"BonusStar_{i + 1}", isCorrect: true,
                                       extra: $"collected={_bonusCollected}/{_bonusTotal}");
                        if (enableVoice) KidVisualFactory.Speak("找到一颗星星！");
                    }
                }
            }

            // 严格约束后星星无法脱离白云路，_offTrackCount 恒为 0（保留字段仅为兼容 CSV extra）
        }
        private Quaternion _cachedFaceCam;   // BuildWorld 里算好的精灵朝向，StartTrial 复用

        /// <summary>
        /// 星星自己飘动：定期换一个方向，偶尔来一阵强风。
        /// 玩家不修正就会被带离云朵，但不至于强到完全控制不了。
        /// </summary>
        private Vector3 DriftForce()
        {
            float now = Time.fixedTime;
            if (now >= _driftNextChange)
            {
                float angle = Random.Range(0f, Mathf.PI * 2f);
                _driftDir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                _driftNextChange = now + Random.Range(0.7f, 1.3f) * Mathf.Max(0.1f, driftChangeSeconds);
                if (Random.value < driftGustChance)
                    _driftGustUntil = now + Random.Range(0.35f, 0.7f);
            }

            float strength = driftForce;
            if (now < _driftGustUntil) strength *= driftGustMultiplier;
            strength *= 0.85f + 0.15f * Mathf.Sin(now * 3.1f);

            // 停靠辅助：星星进入云朵后扰动大幅减弱；在云朵附近时也适当减小，方便停住
            float dockFactor = 1f;
            if (_inTarget) dockFactor = dockAssist;
            else if (_ball != null)
            {
                var ballXZ = new Vector2(_ball.transform.position.x, _ball.transform.position.z);
                var ringXZ = new Vector2(_ringCenter.x, _ringCenter.z);
                if (Vector2.Distance(ballXZ, ringXZ) < targetRadius * 1.6f)
                    dockFactor = Mathf.Lerp(dockAssist, 1f, 0.5f);
            }
            strength *= dockFactor;

            return new Vector3(_driftDir.x, 0f, _driftDir.y) * strength;
        }

        /// <summary>把星星限制在场地内，防止飘出画面后找不回来。</summary>
        private void ClampToPlayArea()
        {
            Vector3 p = _ball.transform.position;
            Vector3 v = _ball.velocity;
            bool changed = false;
            if (p.x < -playAreaHalf) { p.x = -playAreaHalf; v.x = Mathf.Abs(v.x) * 0.4f; changed = true; }
            else if (p.x > playAreaHalf) { p.x = playAreaHalf; v.x = -Mathf.Abs(v.x) * 0.4f; changed = true; }
            if (p.z < -playAreaHalf) { p.z = -playAreaHalf; v.z = Mathf.Abs(v.z) * 0.4f; changed = true; }
            else if (p.z > playAreaHalf) { p.z = playAreaHalf; v.z = -Mathf.Abs(v.z) * 0.4f; changed = true; }
            if (changed)
            {
                _ball.transform.position = p;
                _ball.velocity = v;
            }
        }

        private Vector3 ReadForce()
        {
            Vector3 force = Vector3.zero;
            var imu = IMUReceiver.Instance;
            if (imu != null && imu.IsConnected)
            {
                float roll = invertRollForce ? -imu.Roll : imu.Roll;
                float pitch = invertPitchForce ? -imu.Pitch : imu.Pitch;
                force += new Vector3(roll, 0f, pitch) * forceScale;
            }
            float x = 0f, z = 0f;
            if (Input.GetKey(KeyCode.D)) x += 1f;
            if (Input.GetKey(KeyCode.A)) x -= 1f;
            if (Input.GetKey(KeyCode.W)) z += 1f;
            if (Input.GetKey(KeyCode.S)) z -= 1f;
            force += new Vector3(x, 0f, z) * (keyboardAssistDegrees * forceScale);
            return force;
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                var em = GameEventManager.Instance;
                if (em != null) em.Log(GameEvents.TaskEnd, extra: "abort=esc");
                KidVisualFactory.ShutdownSpeech();
                GameManager.Instance.GoToMainMenu();
                return;
            }
            if (_ball == null) return;

            var events = GameEventManager.Instance;
            Vector2 ballPos = new Vector2(_ball.transform.position.x, _ball.transform.position.z);
            Vector2 ringPos = new Vector2(_ringCenter.x, _ringCenter.z);
            bool inside = Vector2.Distance(ballPos, ringPos) <= targetRadius;

            if (inside && !_inTarget && !_trialDone)
            {
                _inTarget = true;
                if (events != null) events.Log(GameEvents.TargetEnter, targetId: $"Ring_T{_trialIndex + 1}");
                if (enableVoice) KidVisualFactory.Speak("停住，棒！");
            }
            else if (!inside && _inTarget)
            {
                _inTarget = false;
                if (_enteredOnce) _outOfTargetCount++;
                if (events != null) events.Log(GameEvents.TargetExit, targetId: $"Ring_T{_trialIndex + 1}");
                _holdTimer = 0f;
                _holdCard.SetActive(false);
            }

            if (_inTarget)
            {
                _enteredOnce = true;
                _holdTimer += Time.deltaTime;
                _holdCard.SetActive(true);
                _holdFill.fillAmount = Mathf.Clamp01(_holdTimer / holdSeconds);
                if (_holdTimer >= holdSeconds) Success();
            }

            // 轨道玩法：更新进度、收集转弯星星、统计出轨
            if (enableTrack && !_trialDone) UpdateTrackPlay(events);

            // 云朵轻微呼吸（幅度很小，不会变大到遮挡）
            float pulse = 1f + Mathf.Sin(Time.time * 3f) * 0.03f;
            _ringVisual.localScale = Vector3.one * (3.6f * pulse);

            if (_ballVisual != null)
                _ballVisual.localPosition = new Vector3(0f, 0.1f + Mathf.Sin(Time.time * 4f) * 0.02f, 0f);

            if (_trialDone)
            {
                _celebrateTimer += Time.deltaTime;
                if (_medal != null && _medal.gameObject.activeSelf)
                {
                    float s = 1f + Mathf.Sin(_celebrateTimer * 8f) * 0.1f;
                    _medal.rectTransform.localScale = Vector3.one * s;
                }
            }

            UpdateHud();
            if (_trialDone && !_allDone && (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return)))
                NextTrial();
        }

        private void Success()
        {
            _trialDone = true;
            _inTarget = false;
            float completionMs = (Time.realtimeSinceStartup - _trialStartTime) * 1000f;
            var events = GameEventManager.Instance;
            string starExtra = enableTrack ? $";stars={_bonusCollected}/{_bonusTotal};off_track={_offTrackCount}" : string.Empty;
            if (events != null)
            {
                events.Log(GameEvents.HoldSuccess, targetId: $"Ring_T{_trialIndex + 1}",
                           extra: $"hold_ms={holdSeconds * 1000f:0}{starExtra}");
                events.Log(GameEvents.TaskSuccess, isCorrect: true,
                           extra: $"trial={_trialIndex + 1}/{trialCount}{starExtra}");
            }
            TaskResultsWriter.Append(1, events != null ? events.TrialId : string.Empty, true, completionMs,
                                     (holdSeconds * 1000f).ToString("0"),
                                     _outOfTargetCount.ToString(),
                                     $"Ring_T{_trialIndex + 1}",
                                     extra: starExtra.TrimStart(';'));

            _holdCard.SetActive(false);
            _medal.gameObject.SetActive(true);
            _medal.transform.SetAsLastSibling();
            _result.transform.SetAsLastSibling();
            _successPlate.SetActive(true);
            _successPlate.transform.SetAsFirstSibling();
            _result.text = enableTrack && _bonusTotal > 0
                ? $"恭喜获得一颗星星！\n吃到 {_bonusCollected}/{_bonusTotal} 颗小星星"
                : "恭喜获得一颗星星！";
            if (enableVoice) KidVisualFactory.Speak(enableTrack && _bonusTotal > 0
                ? $"太棒啦！吃到 {_bonusCollected} 颗星星，星星睡着啦！"
                : "太棒啦！星星睡着啦！");
        }

        private void NextTrial()
        {
            int next = _trialIndex + 1;
            if (next >= trialCount)
            {
                _allDone = true;
                _result.text = "全完成啦！";
                if (enableVoice) KidVisualFactory.Speak("全部完成，你真棒！");
                return;
            }
            StartTrial(next);
        }

        private void UpdateHud()
        {
            if (_hud == null || !_hud.gameObject.activeSelf) return;
            var imu = IMUReceiver.Instance;
            string conn = imu != null && imu.IsConnected ? "已连接" : "等待数据";
            string roll = imu != null ? imu.Roll.ToString("0.0") : "-";
            string pitch = imu != null ? imu.Pitch.ToString("0.0") : "-";
            string trackInfo = enableTrack
                ? $"  轨道 {_pathProgress * 100f:0}%  星星 {_bonusCollected}/{_bonusTotal}"
                : string.Empty;
            _hud.text = $"{conn}  roll={roll}  pitch={pitch}\n" +
                        $"第 {_trialIndex + 1}/{trialCount} 轮  出圈 {_outOfTargetCount} 次  " +
                        $"保持 {_holdTimer:0.0}/{holdSeconds:0}{trackInfo}";
        }

        private void OnDestroy() { KidVisualFactory.ShutdownSpeech(); }
    }
}
