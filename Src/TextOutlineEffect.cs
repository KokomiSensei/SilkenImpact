using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace SilkenImpact {
    public class TextOutlineEffect : BaseMeshEffect {
        public const float DefaultThicknessRatio = 0.02f;
        public const float DefaultBrightnessMultiplier = 0.35f;
        public const float DefaultSaturationMultiplier = 0.75f;
        private const float AchromaticSaturationThreshold = 0.08f;
        private const float Diag = 0.70710678f;

        private static readonly Vector2[] Directions = new Vector2[] {
            new Vector2(-1f,  0f),
            new Vector2( 1f,  0f),
            new Vector2( 0f, -1f),
            new Vector2( 0f,  1f),
            new Vector2(-Diag, -Diag),
            new Vector2(-Diag,  Diag),
            new Vector2( Diag, -Diag),
            new Vector2( Diag,  Diag),
        };

        [SerializeField] private Color outlineColor = Color.black;
        [SerializeField] private float thicknessRatio = DefaultThicknessRatio;
        [SerializeField] private bool useGraphicAlpha = true;

        private Text cachedText;
        private readonly List<UIVertex> sourceVerts = new List<UIVertex>();
        private readonly List<UIVertex> outputVerts = new List<UIVertex>();

        public static Color DeriveOutlineColor(
            Color textColor,
            float brightnessMultiplier = DefaultBrightnessMultiplier,
            float saturationMultiplier = DefaultSaturationMultiplier) {
            Color.RGBToHSV(textColor, out float h, out float s, out float v);
            if (s < AchromaticSaturationThreshold) {
                return Color.black;
            }
            float derivedS = Mathf.Clamp01(s * Mathf.Max(0f, saturationMultiplier));
            float derivedV = Mathf.Clamp01(v * Mathf.Clamp01(brightnessMultiplier));
            return Color.HSVToRGB(h, derivedS, derivedV);
        }

        public static TextOutlineEffect EnsureOn(Text text, Color color, float thicknessRatio) {
            if (text == null) {
                return null;
            }
            if (!text.TryGetComponent<TextOutlineEffect>(out TextOutlineEffect outline)) {
                outline = text.gameObject.AddComponent<TextOutlineEffect>();
            }
            outline.SetStyle(color, thicknessRatio);
            return outline;
        }

        public void SetStyle(Color color, float ratio) {
            float clampedRatio = Mathf.Max(0f, ratio);
            if (outlineColor == color && Mathf.Approximately(thicknessRatio, clampedRatio)) {
                return;
            }
            outlineColor = color;
            thicknessRatio = clampedRatio;
            if (graphic != null) {
                graphic.SetVerticesDirty();
            }
        }

        public override void ModifyMesh(VertexHelper vh) {
            if (!IsActive() || thicknessRatio <= 0f || outlineColor.a <= 0f) {
                return;
            }

            if (cachedText == null) {
                cachedText = GetComponent<Text>();
            }
            if (cachedText == null) {
                return;
            }

            float localFontSize;
            if (cachedText.resizeTextForBestFit && cachedText.cachedTextGenerator.fontSizeUsedForBestFit > 0) {
                float ppu = cachedText.pixelsPerUnit > 0f ? cachedText.pixelsPerUnit : 1f;
                localFontSize = cachedText.cachedTextGenerator.fontSizeUsedForBestFit / ppu;
            } else {
                localFontSize = cachedText.fontSize;
            }
            float distance = localFontSize * thicknessRatio;
            if (distance <= 0f) {
                return;
            }

            sourceVerts.Clear();
            vh.GetUIVertexStream(sourceVerts);
            int count = sourceVerts.Count;
            if (count == 0) {
                return;
            }

            outputVerts.Clear();
            int needed = count * (Directions.Length + 1);
            if (outputVerts.Capacity < needed) {
                outputVerts.Capacity = needed;
            }

            Color32 baseColor = outlineColor;
            for (int d = 0; d < Directions.Length; d++) {
                Vector2 offset = Directions[d] * distance;
                for (int i = 0; i < count; i++) {
                    UIVertex vt = sourceVerts[i];
                    Vector3 pos = vt.position;
                    pos.x += offset.x;
                    pos.y += offset.y;
                    vt.position = pos;

                    Color32 color = baseColor;
                    if (useGraphicAlpha) {
                        color.a = (byte)((color.a * vt.color.a) / 255);
                    }
                    vt.color = color;
                    outputVerts.Add(vt);
                }
            }

            outputVerts.AddRange(sourceVerts);

            vh.Clear();
            vh.AddUIVertexTriangleStream(outputVerts);
        }
    }
}