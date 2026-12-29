using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace SilkenImpact {
    public static class ScreenSpaceCanvas {
        private static Canvas _screenSpaceCanvas;
        public static readonly string name = "SilkenImpactScreenSpaceCanvas";

        private const string UiLayerName = "UI";
        private const string HudSortingLayerName = "HUD";
        private const int BossCanvasSortingOrder = 50;
        private const float BossCanvasPlaneDistance = 25f;

        private static int GetUiLayer() {
            int uiLayer = LayerMask.NameToLayer(UiLayerName);
            return uiLayer >= 0 ? uiLayer : 5;
        }

        public static void SetLayerRecursively(Transform root) {
            if (root == null) {
                return;
            }
            int uiLayer = GetUiLayer();
            root.gameObject.layer = uiLayer;
            for (int i = 0; i < root.childCount; i++) {
                SetLayerRecursively(root.GetChild(i));
            }
        }

        internal static bool TryBindHudCamera(Canvas canvas) {
            if (canvas == null) {
                return false;
            }

            SetLayerRecursively(canvas.transform);

            Camera hudCamera = GameCameras.instance != null ? GameCameras.instance.hudCamera : null;
            if (hudCamera == null && UIManager.instance != null && UIManager.instance.UICanvas != null) {
                hudCamera = UIManager.instance.UICanvas.worldCamera;
            }

            if (hudCamera != null) {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = hudCamera;
                canvas.planeDistance = BossCanvasPlaneDistance;
                // Unity resets sortingLayerName when switching from ScreenSpaceOverlay to ScreenSpaceCamera.
                canvas.sortingLayerName = HudSortingLayerName;
                canvas.sortingOrder = BossCanvasSortingOrder;
                return true;
            }

            canvas.sortingLayerName = HudSortingLayerName;
            canvas.sortingOrder = BossCanvasSortingOrder;
            return false;
        }

        private sealed class HudCameraBinder : MonoBehaviour {
            private Canvas _canvas;
            private int _hudSortingLayerId;

            private void Awake() {
                _canvas = GetComponent<Canvas>();
                _hudSortingLayerId = SortingLayer.NameToID(HudSortingLayerName);
                TryBindHudCamera(_canvas);
            }

            private void OnEnable() {
                TryBindHudCamera(_canvas);
            }

            private void LateUpdate() {
                if (_canvas != null && (_canvas.worldCamera == null || _canvas.renderMode != RenderMode.ScreenSpaceCamera || (_hudSortingLayerId != 0 && _canvas.sortingLayerID != _hudSortingLayerId))) {
                    TryBindHudCamera(_canvas);
                }
            }
        }

        public static Canvas GetScreenSpaceCanvas {
            get {
                if (_screenSpaceCanvas == null) {
                    var go = GameObject.Find(name);
                    if (go != null) {
                        _screenSpaceCanvas = go.GetComponent<Canvas>();
                        if (_screenSpaceCanvas != null) {
                            if (go.GetComponent<HudCameraBinder>() == null) {
                                go.AddComponent<HudCameraBinder>();
                            }
                            TryBindHudCamera(_screenSpaceCanvas);
                            return _screenSpaceCanvas;
                        }
                    }
                    go = new GameObject(name);
                    go.layer = GetUiLayer();
                    GameObject.DontDestroyOnLoad(go);

                    _screenSpaceCanvas = go.AddComponent<Canvas>();
                    _screenSpaceCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    _screenSpaceCanvas.vertexColorAlwaysGammaSpace = false;
                    _screenSpaceCanvas.sortingLayerName = HudSortingLayerName;
                    _screenSpaceCanvas.sortingOrder = BossCanvasSortingOrder;

                    var scaler = go.AddComponent<CanvasScaler>();
                    scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                    scaler.referenceResolution = new Vector2(26, 14);
                    scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                    scaler.matchWidthOrHeight = 0.5f;
                    scaler.referencePixelsPerUnit = 100;

                    TryBindHudCamera(_screenSpaceCanvas);
                    go.AddComponent<HudCameraBinder>();
                }
                return _screenSpaceCanvas;
            }
        }
    }

}
