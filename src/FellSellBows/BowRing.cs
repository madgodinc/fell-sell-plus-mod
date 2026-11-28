using UnityEngine;
using UnityEngine.UI;

namespace FellSellBows;

// The draw gauge: a ring around the crosshair that fills as the string is drawn and turns gold at
// full draw. It lives on its own overlay canvas, so the game's HUD switches do not touch it, and it
// is shown only while BowDraw is in its draw phase (which needs a bow in hand and the hero in control).
internal static class BowRing
{
    const int Tex = 128;
    const float Size = 56f, Outer = 0.96f, Inner = 0.80f; // canvas units at 1080p; ring edges as shares of the radius
    static readonly Color Track = new(1f, 1f, 1f, 0.22f), Filling = new(1f, 1f, 1f, 0.9f), Full = new(1f, 0.78f, 0.25f, 1f);

    static GameObject _root;
    static Image _fill;
    static RectTransform _ring;
    static float _fullAt = -1f;

    internal static void Tick()
    {
        float pull = BowDraw.Pull;
        if (!BowDraw.Drawing)
        {
            if (_root != null && _root.activeSelf) _root.SetActive(false);
            _fullAt = -1f;
            return;
        }
        if (_root == null) Build();
        if (!_root.activeSelf) _root.SetActive(true);
        bool full = pull >= 0.999f;
        _fill.fillAmount = full ? 1f : pull;
        _fill.color = full ? Full : Filling;
        // A short swell on reaching full draw, then a steady, slightly larger gold ring.
        if (full && _fullAt < 0f) _fullAt = Time.unscaledTime;
        if (!full) _fullAt = -1f;
        float pop = full ? 1.12f + 0.18f * Mathf.Clamp01(1f - (Time.unscaledTime - _fullAt) / 0.18f) : 1f;
        _ring.localScale = new Vector3(pop, pop, 1f);
    }

    static void Build()
    {
        _root = new GameObject("FSB_DrawRing");
        Object.DontDestroyOnLoad(_root);
        _root.hideFlags = HideFlags.HideAndDontSave;
        var canvas = _root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        var scaler = _root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 1f;

        var sprite = RingSprite();
        var ringGo = new GameObject("Ring");
        _ring = ringGo.AddComponent<RectTransform>();
        _ring.SetParent(_root.transform, false);
        _ring.sizeDelta = new Vector2(Size, Size);
        MakeImage(ringGo, sprite, Track);

        var fillGo = new GameObject("Fill");
        var rt = fillGo.AddComponent<RectTransform>();
        rt.SetParent(_ring, false);
        rt.sizeDelta = new Vector2(Size, Size);
        _fill = MakeImage(fillGo, sprite, Filling);
        _fill.type = Image.Type.Filled;
        _fill.fillMethod = Image.FillMethod.Radial360;
        _fill.fillOrigin = 2; // Origin360.Top (the enum is stripped from the game build)
        _fill.fillClockwise = true;
        _fill.fillAmount = 0f;
    }

    static Image MakeImage(GameObject go, Sprite sprite, Color color)
    {
        var img = go.AddComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    static Sprite RingSprite()
    {
        var tex = new Texture2D(Tex, Tex, TextureFormat.RGBA32, false);
        tex.hideFlags = HideFlags.HideAndDontSave;
        tex.wrapMode = TextureWrapMode.Clamp;
        var px = new Color32[Tex * Tex];
        float c = (Tex - 1) * 0.5f, r = Tex * 0.5f;
        for (int y = 0; y < Tex; y++)
            for (int x = 0; x < Tex; x++)
            {
                float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                // One pixel of soft edge on both sides of the band.
                float a = Mathf.Clamp01(r * Outer - d + 0.5f) * Mathf.Clamp01(d - r * Inner + 0.5f);
                px[y * Tex + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        var sprite = Sprite.Create(tex, new Rect(0, 0, Tex, Tex), new Vector2(0.5f, 0.5f), 100f);
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }
}
