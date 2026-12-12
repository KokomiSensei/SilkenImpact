using System;
using UnityEngine;
using UnityEngine.UI;
namespace SilkenImpact {
    public class UIHealthBar : HealthBar {
        [SerializeField] protected Text hpText;
        [SerializeField] protected Text nameText;
        [SerializeField] protected CanvasGroup canvasGroup;

        Vector3 nameTextOriginalScale;
        Vector3 hpTextOriginalScale;
        bool textScaleInitialized;


        protected override void OnStart() {
            base.OnStart();
            GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
            if (!textScaleInitialized) {
                hpTextOriginalScale = hpText?.transform.localScale ?? Vector3.one;
                nameTextOriginalScale = nameText?.transform.localScale ?? Vector3.one;
                textScaleInitialized = true;
                EnsureDefaultOutline(hpText);
                EnsureDefaultOutline(nameText);
            }
        }

        private static void EnsureDefaultOutline(Text text) {
            if (text == null || text.TryGetComponent<TextOutlineEffect>(out _)) {
                return;
            }
            ApplyOutline(
                text,
                TextOutlineEffect.DefaultThicknessRatio,
                TextOutlineEffect.DefaultBrightnessMultiplier,
                TextOutlineEffect.DefaultSaturationMultiplier);
        }

        public void SetOutline(float thicknessRatio, float brightnessMultiplier, float saturationMultiplier) {
            ApplyOutline(hpText, thicknessRatio, brightnessMultiplier, saturationMultiplier);
            ApplyOutline(nameText, thicknessRatio, brightnessMultiplier, saturationMultiplier);
        }

        private static void ApplyOutline(Text text, float thicknessRatio, float brightnessMultiplier, float saturationMultiplier) {
            if (text == null) return;
            Color outlineColor = TextOutlineEffect.DeriveOutlineColor(text.color, brightnessMultiplier, saturationMultiplier);
            TextOutlineEffect.EnsureOn(text, outlineColor, thicknessRatio);
        }
        protected override void Redraw() {
            base.Redraw();
            GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
            OnHealthChanged();
        }

        protected override void OnHealthChanged() {
            hpText.text = $"{Mathf.CeilToInt(currentHealth)}/{Mathf.CeilToInt(maxHealth)}";
        }

        public void SetNameText(string name) {
            if (nameText == null) return;
            nameText.text = name;
        }


        public void SetHpTextColor(Color color) {
            if (hpText == null) return;
            hpText.color = color;
        }

        public void SetHpTextEnabled(bool enabled) {
            if (hpText == null) return;
            hpText.enabled = enabled;
        }

        public override void SetVisibility(bool visible) {
            base.SetVisibility(visible);
            canvasGroup.alpha = visible ? 1 : 0;
        }

        public void SetFont(Font font) {
            if (font == null) return;
            if (hpText != null) {
                hpText.font = font;
            }
            if (nameText != null) {
                nameText.font = font;
            }
        }

        internal void SetNameScale(float value) {
            if (nameText == null) return;
            nameText.transform.localScale = nameTextOriginalScale * value;
        }

        internal void SetHpNumberScale(float value) {
            if (hpText == null) return;
            hpText.transform.localScale = hpTextOriginalScale * value;
        }

        public override void OnAcquireFromPool() {
            base.OnAcquireFromPool();
            if (textScaleInitialized) {
                if (nameText != null) {
                    nameText.transform.localScale = nameTextOriginalScale;
                }
                if (hpText != null) {
                    hpText.transform.localScale = hpTextOriginalScale;
                }
            }
        }

        public override void OnReleaseToPool() {
            base.OnReleaseToPool();
            if (textScaleInitialized) {
                if (nameText != null) {
                    nameText.transform.localScale = nameTextOriginalScale;
                    nameText.text = string.Empty;
                }
                if (hpText != null) {
                    hpText.transform.localScale = hpTextOriginalScale;
                }
            }
            if (canvasGroup != null) {
                canvasGroup.alpha = 0f;
            }
        }
    }
}