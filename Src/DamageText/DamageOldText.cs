using UnityEngine;
using UnityEngine.UI;
namespace SilkenImpact {


    public class DamageOldText : DamageText {
        public Text textComponent;

        protected override void Awake() {
            base.Awake();
            if (textComponent != null) {
                Color outlineColor = TextOutlineEffect.DeriveOutlineColor(textComponent.color);
                TextOutlineEffect.EnsureOn(textComponent, outlineColor, TextOutlineEffect.DefaultThicknessRatio);
            }
        }

        public override void SetOutline(Color color, float thicknessRatio) {
            TextOutlineEffect.EnsureOn(textComponent, color, thicknessRatio);
        }

        public override string DamageString {
            get => textComponent.text;
            set => textComponent.text = value;
        }
        public override Color TextColor {
            get => textComponent.color;
            set => textComponent.color = value;
        }
        public override Font TextFont {
            set {
                if (value == null) return;
                textComponent.font = value;
            }
        }
    }
}