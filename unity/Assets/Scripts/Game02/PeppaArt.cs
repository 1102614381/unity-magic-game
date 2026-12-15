using UnityEngine;

namespace MagicIsland.Game02
{
    /// <summary>
    /// 佩奇风格扁平卡通道具的“程序化画笔”：用像素数组画带描边的圆/椭圆/矩形，
    /// 生成树、花、云、太阳、小猪、精灵圆脸等纹理。全部运行时生成，不依赖外部图片。
    /// 风格要点：明亮纯色块 + 深色描边 + 圆润造型（对标《小猪佩奇》的简笔卡通感）。
    /// 只负责“画什么”，不碰任何判定 / 事件 / 数据契约。
    /// </summary>
    public static class PeppaArt
    {
        // ---------- 佩奇风配色 ----------
        public static readonly Color Sky = new Color(0.60f, 0.87f, 1.00f);      // 明亮天蓝
        public static readonly Color Grass = new Color(0.55f, 0.84f, 0.36f);    // 纯亮绿草地
        public static readonly Color Outline = new Color(0.18f, 0.20f, 0.24f);  // 深灰描边
        public static readonly Color Trunk = new Color(0.72f, 0.47f, 0.26f);    // 树干棕
        public static readonly Color Leaf = new Color(0.30f, 0.72f, 0.33f);     // 树冠绿
        public static readonly Color SunFill = new Color(1.00f, 0.86f, 0.28f);  // 太阳黄
        public static readonly Color CloudFill = new Color(1.00f, 1.00f, 1.00f);// 云白
        public static readonly Color PigPink = new Color(1.00f, 0.65f, 0.72f); // 小猪粉
        public static readonly Color PigNose = new Color(0.98f, 0.52f, 0.62f);  // 猪鼻粉
        public static readonly Color FlowerRed = new Color(0.98f, 0.38f, 0.40f);
        public static readonly Color FlowerYellow = new Color(1.00f, 0.82f, 0.25f);
        public static readonly Color White = new Color(1f, 1f, 1f);
        public static readonly Color Black = new Color(0.12f, 0.13f, 0.16f);

        private const int DEFAULT_SIZE = 128;

        // ---------- 画布 ----------
        private sealed class Canvas
        {
            public readonly int W, H;
            public readonly Color[] Px;
            public Canvas(int w, int h)
            {
                W = w; H = h;
                Px = new Color[w * h];
                for (int i = 0; i < Px.Length; i++) Px[i] = Color.clear;
            }
            private void Put(int x, int y, Color c)
            {
                if (x < 0 || y < 0 || x >= W || y >= H) return;
                Px[y * W + x] = c;
            }
            /// <summary>画实心圆（像素坐标，y 向上）。</summary>
            public void Disc(float cx, float cy, float radius, Color c)
            {
                int x0 = Mathf.FloorToInt(cx - radius) - 1;
                int x1 = Mathf.CeilToInt(cx + radius) + 1;
                int y0 = Mathf.FloorToInt(cy - radius) - 1;
                int y1 = Mathf.CeilToInt(cy + radius) + 1;
                float r2 = radius * radius;
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                        if (dx * dx + dy * dy <= r2) Put(x, y, c);
                    }
            }
            /// <summary>画带描边的圆：先大一号描边，再小一号填充。</summary>
            public void OutlinedDisc(float cx, float cy, float radius, Color fill, Color edge, float edgeW)
            {
                Disc(cx, cy, radius, edge);
                Disc(cx, cy, Mathf.Max(0f, radius - edgeW), fill);
            }
            /// <summary>画带描边的椭圆（宽高可不同）。</summary>
            public void OutlinedEllipse(float cx, float cy, float rx, float ry, Color fill, Color edge, float edgeW)
            {
                Ellipse(cx, cy, rx, ry, edge);
                Ellipse(cx, cy, Mathf.Max(0f, rx - edgeW), Mathf.Max(0f, ry - edgeW), fill);
            }
            private void Ellipse(float cx, float cy, float rx, float ry, Color c)
            {
                int x0 = Mathf.FloorToInt(cx - rx) - 1, x1 = Mathf.CeilToInt(cx + rx) + 1;
                int y0 = Mathf.FloorToInt(cy - ry) - 1, y1 = Mathf.CeilToInt(cy + ry) + 1;
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = (x + 0.5f - cx) / rx, dy = (y + 0.5f - cy) / ry;
                        if (dx * dx + dy * dy <= 1f) Put(x, y, c);
                    }
            }
            /// <summary>画带描边的竖矩形（树干）。</summary>
            public void OutlinedRect(float cx, float cy, float w, float h, Color fill, Color edge, float edgeW)
            {
                Rect(cx, cy, w + edgeW * 2f, h + edgeW * 2f, edge);
                Rect(cx, cy, w, h, fill);
            }
            private void Rect(float cx, float cy, float w, float h, Color c)
            {
                int x0 = Mathf.FloorToInt(cx - w * 0.5f), x1 = Mathf.CeilToInt(cx + w * 0.5f);
                int y0 = Mathf.FloorToInt(cy - h * 0.5f), y1 = Mathf.CeilToInt(cy + h * 0.5f);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++) Put(x, y, c);
            }
            public Texture2D ToTexture()
            {
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Bilinear;
                tex.SetPixels(Px);
                tex.Apply();
                return tex;
            }
        }

        private static Texture2D Make(int size, System.Action<Canvas> draw)
        {
            var c = new Canvas(size, size);
            draw(c);
            return c.ToTexture();
        }

        // ---------- 具体道具 ----------

        /// <summary>圆冠树：粗棕树干 + 三层叠圆树冠，深色描边。</summary>
        public static Texture2D MakeTree()
        {
            return Make(DEFAULT_SIZE, c =>
            {
                float mid = DEFAULT_SIZE * 0.5f;
                // 树干
                c.OutlinedRect(mid, 26f, 20f, 46f, Trunk, Outline, 3f);
                // 树冠：三圆叠放（佩奇式圆润）
                c.OutlinedDisc(mid - 22f, 68f, 30f, Leaf, Outline, 3f);
                c.OutlinedDisc(mid + 22f, 68f, 30f, Leaf, Outline, 3f);
                c.OutlinedDisc(mid, 88f, 36f, Leaf, Outline, 3f);
            });
        }

        /// <summary>简笔小花：5 片花瓣 + 黄花心 + 深色描边。</summary>
        public static Texture2D MakeFlower(Color petal)
        {
            return Make(DEFAULT_SIZE, c =>
            {
                float mid = DEFAULT_SIZE * 0.5f;
                for (int i = 0; i < 5; i++)
                {
                    float ang = i * 72f * Mathf.Deg2Rad + Mathf.PI * 0.5f;
                    float px = mid + Mathf.Cos(ang) * 30f;
                    float py = mid + Mathf.Sin(ang) * 30f;
                    c.OutlinedDisc(px, py, 20f, petal, Outline, 3f);
                }
                c.OutlinedDisc(mid, mid, 18f, FlowerYellow, Outline, 3f);
            });
        }

        /// <summary>团状白云：四个圆叠成一朵，柔和浅描边。</summary>
        public static Texture2D MakeCloud()
        {
            return Make(DEFAULT_SIZE, c =>
            {
                Color softEdge = new Color(0.82f, 0.90f, 0.96f);
                c.OutlinedDisc(40f, 58f, 26f, CloudFill, softEdge, 2f);
                c.OutlinedDisc(88f, 70f, 34f, CloudFill, softEdge, 2f);
                c.OutlinedDisc(128f, 56f, 28f, CloudFill, softEdge, 2f);
                c.OutlinedDisc(84f, 50f, 36f, CloudFill, softEdge, 2f);
            });
        }

        /// <summary>笑脸太阳：放射光芒 + 黄圆盘 + 眼睛 + 微笑 + 腮红。</summary>
        public static Texture2D MakeSun()
        {
            return Make(DEFAULT_SIZE, c =>
            {
                float mid = DEFAULT_SIZE * 0.5f;
                // 8 条光芒
                for (int i = 0; i < 8; i++)
                {
                    float ang = i * 45f * Mathf.Deg2Rad;
                    float bx = mid + Mathf.Cos(ang) * 54f;
                    float by = mid + Mathf.Sin(ang) * 54f;
                    c.Disc(bx, by, 9f, SunFill);
                }
                // 太阳盘
                c.OutlinedDisc(mid, mid, 46f, SunFill, Outline, 3f);
                // 眼睛
                c.Disc(mid - 15f, mid + 6f, 4.5f, Black);
                c.Disc(mid + 15f, mid + 6f, 4.5f, Black);
                // 微笑（一条向下弯的弧：几个圆点）
                for (int i = -3; i <= 3; i++)
                {
                    float px = mid + i * 5f;
                    float py = mid - 6f - (3f - Mathf.Abs(i)) * 1.6f;
                    c.Disc(px, py, 2.6f, Black);
                }
                // 腮红
                c.Disc(mid - 27f, mid - 4f, 5f, new Color(1f, 0.55f, 0.5f, 0.7f));
                c.Disc(mid + 27f, mid - 4f, 5f, new Color(1f, 0.55f, 0.5f, 0.7f));
            });
        }

        /// <summary>简笔小猪：粉圆脸 + 两耳 + 猪鼻(鼻孔) + 眼睛 + 腮红。</summary>
        public static Texture2D MakePig()
        {
            return Make(DEFAULT_SIZE, c =>
            {
                float mid = DEFAULT_SIZE * 0.5f;
                // 耳朵（三角感：小圆+描边，放在脸后上部）
                c.OutlinedDisc(mid - 30f, 96f, 16f, PigPink, Outline, 3f);
                c.OutlinedDisc(mid + 30f, 96f, 16f, PigPink, Outline, 3f);
                // 脸
                c.OutlinedEllipse(mid, 62f, 50f, 44f, PigPink, Outline, 3f);
                // 眼睛
                c.Disc(mid - 17f, 74f, 4.5f, Black);
                c.Disc(mid + 17f, 74f, 4.5f, Black);
                // 猪鼻（椭圆+两鼻孔）
                c.OutlinedEllipse(mid, 52f, 24f, 17f, PigNose, Outline, 2.5f);
                c.Disc(mid - 9f, 52f, 3.5f, Outline);
                c.Disc(mid + 9f, 52f, 3.5f, Outline);
                // 腮红
                c.Disc(mid - 36f, 56f, 6f, new Color(1f, 0.45f, 0.55f, 0.6f));
                c.Disc(mid + 36f, 56f, 6f, new Color(1f, 0.45f, 0.55f, 0.6f));
            });
        }

        /// <summary>佩奇风精灵圆脸：纯色圆脸 + 描边 + 眼睛 + 微笑 + 腮红，颜色可区分 6 只。</summary>
        public static Texture2D MakeSpiritFace(Color faceColor)
        {
            return Make(DEFAULT_SIZE, c =>
            {
                float mid = DEFAULT_SIZE * 0.5f;
                // 头顶两根小触角（圆点），增加可爱度与辨识度
                c.OutlinedDisc(mid - 18f, 112f, 9f, faceColor, Outline, 2.5f);
                c.OutlinedDisc(mid + 18f, 112f, 9f, faceColor, Outline, 2.5f);
                // 脸
                c.OutlinedDisc(mid, mid, 50f, faceColor, Outline, 3.5f);
                // 眼睛（白底 + 黑瞳，更有神）
                c.Disc(mid - 18f, mid + 8f, 9f, White);
                c.Disc(mid + 18f, mid + 8f, 9f, White);
                c.Disc(mid - 18f, mid + 8f, 4.5f, Black);
                c.Disc(mid + 18f, mid + 8f, 4.5f, Black);
                // 微笑
                for (int i = -3; i <= 3; i++)
                {
                    float px = mid + i * 5.5f;
                    float py = mid - 14f - (3f - Mathf.Abs(i)) * 1.8f;
                    c.Disc(px, py, 2.8f, Outline);
                }
                // 腮红
                c.Disc(mid - 32f, mid - 8f, 6f, new Color(1f, 0.5f, 0.55f, 0.55f));
                c.Disc(mid + 32f, mid - 8f, 6f, new Color(1f, 0.5f, 0.55f, 0.55f));
            });
        }
    }
}
