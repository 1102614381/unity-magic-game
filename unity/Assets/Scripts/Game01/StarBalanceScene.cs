using MagicIsland.Core;
using MagicIsland.IMU;
using MagicIsland.UI;
using UnityEngine;
using UnityEngine.UI;

namespace MagicIsland.Game01
{
    /// <summary>
    /// G1 睡觉星星岛（低龄儿童版）：
    /// 每轮随机生成一条“三次转弯、不自交、无十字路口”的金色星光大道；
    /// 三个转角各有一颗星星，终点是云上星星帐篷小屋。
    /// 判定/事件与 V1.1 完全一致；视觉使用用户提供的夜空背景、金色轨道、帐篷小屋素材。
    /// 2D 精灵统一用 SpriteRenderer 且正对相机，绝不倒置。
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
        [Tooltip("终点云上星星帐篷小屋的显示宽度（世界单位）")]
        [SerializeField] private float houseVisualWidth = 4.6f;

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

        [Header("轨道玩法（金色星光大道 + 三转角星星）")]
        [Tooltip("开启后星星必须沿金色轨道走，不能脱离轨道；关闭则回到原来的自由滚动态")]
        [SerializeField] private bool enableTrack = true;
        [Tooltip("轨道的判定半宽（每回合略微变窄，形成难度递增）")]
        [SerializeField] private float trackHalfWidth = 1.25f;
        [Tooltip("每回合把轨道半宽缩小一点")]
        [SerializeField] private float trackNarrowPerTrial = 0.08f;
        [Tooltip("转角处星星的收集半径")]
        [SerializeField] private float starPickupRadius = 1.15f;

        private Rigidbody _ball;
        private Transform _ring;
        private Transform _ringVisual;
        private Transform _ballVisual;
        private Text _hud;
        private Text _result;
        private Image _medal;
        private GameObject _holdCard;
        private Text _holdText;
        private GameObject _successPlate;
        private Sprite _generatedRailSprite;                  // 程序化一次性生成的整条轨道贴图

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
        private int[] _bonusPathIndices;               // 三颗星星对应的路径折点索引
        private int _bonusTotal;
        private int _bonusCollected;
        private Text _scoreText;                       // 右上角分数显示
        private float _pathProgress;                   // 当前球在轨道上的进度（0..1）
        private int _offTrackCount;                    // 硬约束后恒为 0，仅为兼容 CSV extra 字段
        private float _currentHalfWidth;               // 本回合轨道半宽（逐回合变窄）
        private bool _gateHintShown;                   // 星星没找齐时，本次停靠是否已提示过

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
            // 2D 俯视：相机正对 XZ 平面，用户提供的夜空图作为满屏底图
            cam.transform.position = new Vector3(0f, 18f, 0f);
            cam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            cam.orthographic = true;
            cam.orthographicSize = 11f;
            cam.farClipPlane = 200f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.03f, 0.04f, 0.11f);

            // 夜空底图铺满整个可见区域（按相机宽高比缩放），不留下黑边
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "NightSkyGround";
            float halfH = cam.orthographicSize + 1f;
            float halfW = halfH * Mathf.Max(1f, cam.aspect) + 1f;
            ground.transform.localScale = new Vector3(halfW * 2f / 10f, 1f, halfH * 2f / 10f);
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

            // 终点视觉：用户指定的“云上星星帐篷小屋”。独立于判定圆柱，避免继承扁平缩放。
            var ringVisualGo = new GameObject("StarHouseVisual");
            ringVisualGo.transform.position = new Vector3(0f, 0.12f, 0f);
            ringVisualGo.transform.rotation = faceCam;
            ringVisualGo.transform.localScale = new Vector3(houseVisualWidth, houseVisualWidth, 1f);
            var ringSr = ringVisualGo.AddComponent<SpriteRenderer>();
            var houseSprite = KidVisualFactory.LoadSprite("star_house");
            ringSr.sprite = houseSprite != null ? houseSprite : KidVisualFactory.LoadSprite("cloud_station");
            ringSr.sortingOrder = 5;
            _ringVisual = ringVisualGo.transform;

            // 夜空背景已经带星星和月亮，这里只补几颗靠近轨道的小星光，避免画面太乱
            AddFlatSprite(faceCam, new Vector3(-9.2f, 0f, 4.6f), "icon_star_medal", 0.55f, 2);
            AddFlatSprite(faceCam, new Vector3(9.4f, 0f, 4.2f), "icon_star_medal", 0.5f, 2);
            AddFlatSprite(faceCam, new Vector3(8.6f, 0f, -5.6f), "icon_star_medal", 0.45f, 2);

            // 参考图底部的大白云：放在铁轨之下，不遮挡玩法
            var floatCloud = KidVisualFactory.LoadSprite("cloud_float");
            if (floatCloud != null)
            {
                AddCloudDeco(faceCam, floatCloud, new Vector3(-10.5f, 0f, -8.2f), 5.2f);
                AddCloudDeco(faceCam, floatCloud, new Vector3(10.5f, 0f, -8.2f), 5.4f);
                AddCloudDeco(faceCam, floatCloud, new Vector3(-9.6f, 0f, 7.4f), 3.0f);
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
        /// 每轮随机生成一条只有 3 个直角弯、不自交、且【绝不封闭成环】的星光大道。
        /// 从四角之一朝场地内部出发；三次转弯方向严格交替（左-右-左 或 右-左-右），
        /// 得到 Z 字/阶梯形开口轨道，末端与起点相隔很远，不可能绕回起点形成"回"字闭环。
        /// 三个转角放星星，终点是路径末端。
        /// </summary>
        private Vector2[] BuildRandomPath()
        {
            for (int attempt = 0; attempt < 240; attempt++)
            {
                Vector2 p0;
                Vector2 dir;
                float turn; // +1 = 左转，-1 = 右转（相对当前前进方向）
                int corner = Random.Range(0, 4);
                switch (corner)
                {
                    case 0: p0 = new Vector2(-7.6f, -6.4f); dir = Vector2.right; turn =  1f; break; // 左下 → 右上
                    case 1: p0 = new Vector2( 7.6f, -6.4f); dir = Vector2.left;  turn = -1f; break; // 右下 → 左上
                    case 2: p0 = new Vector2(-7.6f,  6.4f); dir = Vector2.right; turn = -1f; break; // 左上 → 右下
                    default: p0 = new Vector2(7.6f,  6.4f); dir = Vector2.left;  turn =  1f; break; // 右上 → 左下
                }

                var pts = new System.Collections.Generic.List<Vector2> { p0 };
                for (int k = 0; k < 4; k++)
                {
                    // 段长下限必须大于“两个转角臂长 + 一段可见直线”，否则直线片会被挤成小块
                    float len = Random.Range(4.6f, 6.6f);
                    pts.Add(pts[pts.Count - 1] + dir * len);
                    if (k < 3)
                    {
                        dir = new Vector2(-dir.y * turn, dir.x * turn);
                        turn = -turn; // 严格交替转向，杜绝封闭环形
                    }
                }

                bool inside = true;
                for (int i = 0; i < pts.Count; i++)
                {
                    if (Mathf.Abs(pts[i].x) > 8.6f || Mathf.Abs(pts[i].y) > 7.4f) { inside = false; break; }
                }
                if (!inside) continue;

                // 开口校验：起点与终点必须离得足够远，否则仍可能视觉上像闭环
                if (Vector2.Distance(pts[0], pts[4]) < 5f) continue;

                // 不相邻的段不能相交、也不能贴太近，否则视觉上会像压叠的十字路口
                if (SegmentsIntersect(pts[0], pts[1], pts[2], pts[3])) continue;
                if (MinSegmentDistance(pts[0], pts[1], pts[2], pts[3]) < 2.9f) continue;
                if (SegmentsIntersect(pts[1], pts[2], pts[3], pts[4])) continue;
                if (MinSegmentDistance(pts[1], pts[2], pts[3], pts[4]) < 2.9f) continue;

                return pts.ToArray();
            }

            // 兜底：极端随机失败时用一条开口阶梯形轨道
            return new[]
            {
                new Vector2(-7.2f, -4f), new Vector2(-1.8f, -4f),
                new Vector2(-1.8f, 1f), new Vector2(4.2f, 1f), new Vector2(4.2f, 5f)
            };
        }

        private static float Cross2(Vector2 a, Vector2 b) { return a.x * b.y - a.y * b.x; }

        private static bool SegmentsIntersect(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            float d1 = Cross2(d - c, a - c), d2 = Cross2(d - c, b - c);
            float d3 = Cross2(b - a, c - a), d4 = Cross2(b - a, d - a);
            return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) &&
                   ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
        }

        private static float MinSegmentDistance(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            float best = float.MaxValue;
            for (int i = 0; i <= 20; i++)
            {
                Vector2 p = Vector2.Lerp(a, b, i / 20f);
                for (int j = 0; j <= 20; j++)
                {
                    Vector2 q = Vector2.Lerp(c, d, j / 20f);
                    float dist = Vector2.Distance(p, q);
                    if (dist < best) best = dist;
                }
            }
            return best;
        }

        /// <summary>按当前随机路径重建金色星光大道，并在三个转角放静止加分星星。</summary>
        private void RebuildTrack(Quaternion faceCam)
        {
            if (_path == null || _path.Length < 2) return;

            // 清理上一条轨道（运行时生成的贴图/精灵需手动释放，否则每轮重建会泄漏）
            if (_trackRoot != null) Destroy(_trackRoot);
            if (_generatedRailSprite != null)
            {
                if (_generatedRailSprite.texture != null) Destroy(_generatedRailSprite.texture);
                Destroy(_generatedRailSprite);
                _generatedRailSprite = null;
            }
            _trackRoot = new GameObject("StarRailPath");
            // 父节点保持 identity：路径点是世界 XZ 坐标，避免子节点被 faceCam 旋转导致错位。
            _trackRoot.transform.rotation = Quaternion.identity;

            // 累计长度表
            _pathCumLen = new float[_path.Length];
            _pathTotalLen = 0f;
            for (int i = 0; i < _path.Length; i++)
            {
                _pathCumLen[i] = _pathTotalLen;
                if (i < _path.Length - 1) _pathTotalLen += Vector2.Distance(_path[i], _path[i + 1]);
            }

            // 一次性程序化生成整条金色轨道贴图：按用户给的轨道素材风格（金黄踏面+枕木格纹+发光白边），
            // 在当前随机路径上逐像素绘制成一整张图，整条轨道无拼接缝、转角天然圆润、风格完全统一。
            float roadWidth = _currentHalfWidth * 1.55f;
            _generatedRailSprite = BuildRailSprite(_path, roadWidth);
            if (_generatedRailSprite != null)
            {
                var railGo = new GameObject("StarRailWhole");
                railGo.transform.SetParent(_trackRoot.transform, false);
                railGo.transform.position = new Vector3(0f, 0.08f, 0f);
                railGo.transform.rotation = faceCam;
                var railSr = railGo.AddComponent<SpriteRenderer>();
                railSr.sprite = _generatedRailSprite;
                railSr.color = Color.white;
                railSr.sortingOrder = 2;                                 // 夜空之上、星星之下
            }

            // 三个转角各放一颗静止加分星星
            _bonusPathIndices = new[] { 1, 2, 3 };
            var starSprite = KidVisualFactory.LoadSprite("icon_star_medal");
            _bonusStars = new GameObject[_bonusPathIndices.Length];
            _bonusTaken = new bool[_bonusPathIndices.Length];
            _bonusTotal = _bonusPathIndices.Length;
            _bonusCollected = 0;
            for (int i = 0; i < _bonusPathIndices.Length; i++)
            {
                int pointIndex = _bonusPathIndices[i];
                var go = new GameObject("BonusStar_" + pointIndex);
                go.transform.SetParent(_trackRoot.transform, false);
                go.transform.localPosition = new Vector3(_path[pointIndex].x, 0.35f, _path[pointIndex].y);
                go.transform.rotation = faceCam;                         // 正对相机
                go.transform.localScale = Vector3.one * 1.15f;
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = starSprite;
                sr.sortingOrder = 9;
                go.AddComponent<KidSpin>().degreesPerSecond = 60f;
                _bonusStars[i] = go;
                _bonusTaken[i] = false;
            }
        }

        /// <summary>
        /// 一次性生成整条轨道贴图。按用户给的金色轨道素材风格绘制：
        /// 金黄踏面 + 枕木格纹 + 白色发光描边；转角由“到折线的最短距离”自然形成圆角。
        /// 纹理按世界坐标铺满 x∈[-11,11]、z∈[-9.5,9.5]，faceCam 下局部 X 对应世界 -X。
        /// </summary>
        private static Sprite BuildRailSprite(Vector2[] path, float roadWidth)
        {
            const int W = 880, H = 760, PPU = 40;
            const float minX = -11f, minZ = -9.5f;

            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.name = "StarRailWholeTexture";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            // 累计弧长（枕木纹理沿路径均匀铺开）
            float[] cum = new float[path.Length];
            for (int i = 1; i < path.Length; i++)
                cum[i] = cum[i - 1] + Vector2.Distance(path[i - 1], path[i]);

            float half = roadWidth * 0.5f;
            float edge = 0.10f, glow = 0.42f, plankStep = 0.30f;
            var pixels = new Color32[W * H];

            for (int py = 0; py < H; py++)
            {
                float z = minZ + (py + 0.5f) / PPU;
                for (int px = 0; px < W; px++)
                {
                    float x = -minX - (px + 0.5f) / PPU;

                    // 到折线的最短距离 + 最近点弧长
                    float bestD2 = float.MaxValue, bestS = 0f;
                    for (int i = 0; i < path.Length - 1; i++)
                    {
                        Vector2 a = path[i], b = path[i + 1];
                        float dx = b.x - a.x, dz = b.y - a.y;
                        float segLen2 = dx * dx + dz * dz;
                        if (segLen2 < 0.0001f) continue;
                        float t = Mathf.Clamp01(((x - a.x) * dx + (z - a.y) * dz) / segLen2);
                        float cx = a.x + dx * t, cz = a.y + dz * t;
                        float ex = x - cx, ez = z - cz;
                        float d2 = ex * ex + ez * ez;
                        if (d2 < bestD2)
                        {
                            bestD2 = d2;
                            bestS = cum[i] + t * Mathf.Sqrt(segLen2);
                        }
                    }
                    // 端点/折点也纳入，保证两端是圆头、转角是圆角
                    for (int i = 0; i < path.Length; i++)
                    {
                        float ex = x - path[i].x, ez = z - path[i].y;
                        float d2 = ex * ex + ez * ez;
                        if (d2 < bestD2) { bestD2 = d2; bestS = cum[i]; }
                    }

                    float d = Mathf.Sqrt(bestD2);
                    Color32 c = new Color32(0, 0, 0, 0);

                    if (d > half && d <= half + glow)
                    {
                        float t = (half + glow - d) / glow;
                        byte a = (byte)Mathf.Clamp(0.42f * t * t * 255f, 0f, 255f);
                        c = new Color32(255, 232, 165, a);
                    }
                    else if (d <= half)
                    {
                        float ph = (bestS / plankStep) % 1f;
                        float cr = (d / plankStep) % 1f;
                        float shade = (ph < 0.16f ? 0.80f : 1f) * (cr < 0.07f ? 0.92f : 1f);
                        float center = 1f - Mathf.Clamp01(d / half);
                        float bright = 1f + 0.08f * center;
                        byte r = (byte)Mathf.Clamp(250f * shade * bright, 0f, 255f);
                        byte g = (byte)Mathf.Clamp(203f * shade * bright, 0f, 255f);
                        byte b = (byte)Mathf.Clamp(112f * shade * bright, 0f, 255f);
                        if (d > half - edge) { r = 255; g = 246; b = 205; }
                        c = new Color32(r, g, b, 255);
                    }

                    pixels[py * W + px] = c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);                                      // 无 mipmap，省内存
            return Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), PPU);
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
            var titleSleepyStar = KidVisualFactory.LoadSprite("star_sleepy");
            KidVisualFactory.CreateSpriteImage(canvas.transform,
                                               titleSleepyStar != null ? titleSleepyStar : starIcon,
                                               92f, 92f,
                                               new Vector2(0.5f, 1f), new Vector2(0f, -34f), "TitleStar");
            var title = UIFactory.CreateText(canvas.transform, "睡觉星星岛", 44, TextAnchor.UpperCenter,
                                             KidVisualFactory.CandyYellow, false);
            var titleRt = title.rectTransform;
            titleRt.anchorMin = new Vector2(0.5f, 1f);
            titleRt.anchorMax = new Vector2(0.5f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.sizeDelta = new Vector2(460f, 78f);
            titleRt.anchoredPosition = new Vector2(0f, -120f);
            var titleOutline = title.gameObject.AddComponent<Outline>();
            titleOutline.effectColor = new Color(0.85f, 0.42f, 0.12f, 1f);
            titleOutline.effectDistance = new Vector2(3f, -3f);
            var titleShadow = title.gameObject.AddComponent<Shadow>();
            titleShadow.effectColor = new Color(0.20f, 0.10f, 0.38f, 0.85f);
            titleShadow.effectDistance = new Vector2(0f, -6f);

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

            // 停留终点时只显示“回家中”三个字，不要白框和进度条
            _holdCard = new GameObject("HoldCard", typeof(RectTransform));
            _holdCard.transform.SetParent(canvas.transform, false);
            var hbRt = _holdCard.GetComponent<RectTransform>();
            hbRt.anchorMin = new Vector2(0.5f, 0.5f);
            hbRt.anchorMax = new Vector2(0.5f, 0.5f);
            hbRt.pivot = new Vector2(0.5f, 0.5f);
            hbRt.sizeDelta = new Vector2(420f, 110f);
            hbRt.anchoredPosition = new Vector2(0f, -150f);

            var holdText = UIFactory.CreateText(_holdCard.transform, "回家中", 54, TextAnchor.MiddleCenter,
                                                KidVisualFactory.CandyYellow, false);
            _holdText = holdText;
            var htRt = holdText.rectTransform;
            htRt.anchorMin = Vector2.zero;
            htRt.anchorMax = Vector2.one;
            htRt.offsetMin = Vector2.zero;
            htRt.offsetMax = Vector2.zero;
            var holdOutline = holdText.gameObject.AddComponent<Outline>();
            holdOutline.effectColor = new Color(0.28f, 0.14f, 0.50f, 1f);
            holdOutline.effectDistance = new Vector2(3f, -3f);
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
            resultRect.sizeDelta = new Vector2(800f, 100f);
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
            plateRt.sizeDelta = new Vector2(820f, 104f);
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
            _gateHintShown = false;

            Quaternion faceCam = _cachedFaceCam;

            if (enableTrack)
            {
                // 每轮随机生成一条新的无十字轨道；路随回合略微变窄，增加难度
                _currentHalfWidth = Mathf.Max(0.82f, trackHalfWidth - trackNarrowPerTrial * index);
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
                KidVisualFactory.Speak(enableTrack ? "沿着金色星光大道走，叫醒三颗小星星，回云朵上的家" : "把星星送到云朵上睡觉觉");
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
                    int pointIndex = _bonusPathIndices[i];
                    Vector2 starPos = _path[pointIndex]; // 三个转角折点
                    if (Vector2.Distance(p, starPos) <= starPickupRadius)
                    {
                        _bonusTaken[i] = true;
                        _bonusCollected++;
                        Destroy(_bonusStars[i]);
                        if (_scoreText != null) _scoreText.text = $"★ {_bonusCollected}/{_bonusTotal}";
                        if (events != null)
                            events.Log(GameEvents.ActionEnd, targetId: $"BonusStar_{pointIndex + 1}", isCorrect: true,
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

            bool readyToDock = !enableTrack || _bonusCollected >= _bonusTotal;

            if (inside && !readyToDock && !_trialDone)
            {
                // 还没叫醒三颗星星：只给温和提示，不进入停留判定，也不记目标进入事件
                _holdCard.SetActive(true);
                if (_holdText != null) _holdText.text = "先找星星哦";
                if (!_gateHintShown)
                {
                    _gateHintShown = true;
                    if (enableVoice) KidVisualFactory.Speak("先把三颗小星星叫醒吧");
                }
            }
            else if (inside && readyToDock && !_inTarget && !_trialDone)
            {
                _inTarget = true;
                if (_holdText != null) _holdText.text = "回家中";
                if (events != null) events.Log(GameEvents.TargetEnter, targetId: $"Ring_T{_trialIndex + 1}");
                if (enableVoice) KidVisualFactory.Speak("停住，棒！");
            }
            else if (!inside)
            {
                if (_inTarget)
                {
                    _inTarget = false;
                    if (_enteredOnce) _outOfTargetCount++;
                    if (events != null) events.Log(GameEvents.TargetExit, targetId: $"Ring_T{_trialIndex + 1}");
                }
                _holdTimer = 0f;
                _holdCard.SetActive(false);
                _gateHintShown = false;
            }

            if (_inTarget)
            {
                _enteredOnce = true;
                _holdTimer += Time.deltaTime;
                _holdCard.SetActive(true);
                if (_holdTimer >= holdSeconds) Success();
            }

            // 轨道玩法：更新进度、收集转弯星星、统计出轨
            if (enableTrack && !_trialDone) UpdateTrackPlay(events);

            // 帐篷小屋轻微呼吸（幅度很小，不会变大到遮挡）
            float pulse = 1f + Mathf.Sin(Time.time * 3f) * 0.03f;
            float houseScale = houseVisualWidth * pulse;
            _ringVisual.localScale = new Vector3(houseScale, houseScale, 1f);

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
                ? $"恭喜吃到{_bonusCollected}/{_bonusTotal}颗星星"
                : "恭喜吃到星星！";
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

        private void OnDestroy()
        {
            if (_generatedRailSprite != null)
            {
                if (_generatedRailSprite.texture != null) Destroy(_generatedRailSprite.texture);
                Destroy(_generatedRailSprite);
                _generatedRailSprite = null;
            }
            KidVisualFactory.ShutdownSpeech();
        }
    }
}
