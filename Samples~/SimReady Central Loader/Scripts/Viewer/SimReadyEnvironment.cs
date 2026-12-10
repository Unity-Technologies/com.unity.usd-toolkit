using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Unity.USDToolkit.Samples.SimReadyCentral
{
    /// <summary>What the camera clears to behind the asset.</summary>
    public enum SimReadyBackground
    {
        /// <summary>The camera as the scene has it: nothing is changed.</summary>
        Scene,
        Charcoal,
        Grey,
        Light,
        White,
        Black,
        /// <summary>The scene's skybox (Lighting settings), or Charcoal when it has none.</summary>
        Sky,
    }

    /// <summary>The lights and ambient light the asset is seen under.</summary>
    public enum SimReadyLighting
    {
        /// <summary>The scene's own lights and ambient light: nothing is changed.</summary>
        Scene,
        /// <summary>Three-point: a warm key, a cool fill and a rim light, neutral ambient.</summary>
        Studio,
        /// <summary>A high warm sun and a blue sky.</summary>
        Daylight,
        /// <summary>A dim overhead light with soft shadows and bright, even ambient light.</summary>
        Overcast,
        /// <summary>A low side light and a cool rim on a dark ambient.</summary>
        Dramatic,
    }

    /// <summary>
    /// The viewer's background and lighting scenario, set from the runtime panel or the Editor
    /// window. It sits on the camera, next to <see cref="SimReadyStageDecor"/>. A scenario adds
    /// its own lights (hidden, never saved), turns the scene's lights off and sets the ambient
    /// light; <see cref="SimReadyLighting.Scene"/> gives the scene its lights and ambient back.
    /// Likewise a background sets the camera's clear flags and colour, and
    /// <see cref="SimReadyBackground.Scene"/> restores them. What the scene had is saved with
    /// this component, so it is restored after a save, a reload or Play Mode, and when the
    /// component is removed in the Editor.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class SimReadyEnvironment : MonoBehaviour
    {
        public static readonly string[] BackgroundNames = { "Scene camera", "Charcoal", "Grey", "Light", "White", "Black", "Sky" };
        public static readonly string[] LightingNames = { "Scene lights", "Studio", "Daylight", "Overcast", "Dramatic" };

        [Tooltip("What the camera clears to. Scene leaves the camera as it is.")]
        public SimReadyBackground Background = SimReadyBackground.Scene;

        [Tooltip("The lights and ambient light. Scene leaves the scene's own lights on.")]
        public SimReadyLighting Lighting = SimReadyLighting.Scene;

        // What the scene had before a background or a scenario replaced it.
        [Serializable]
        private sealed class CameraState
        {
            public bool Captured;
            public CameraClearFlags ClearFlags;
            public Color Color;
        }

        [Serializable]
        private sealed class LightingState
        {
            public bool Captured;
            public AmbientMode Mode;
            public Color Sky;
            public Color Equator;
            public Color Ground;
            public float Intensity;
            public Light Sun;
            public List<Light> TurnedOff = new List<Light>();
        }

        private struct RigLight
        {
            public Vector3 Euler;
            public Color Color;
            public float Intensity;
            public LightShadows Shadows;
            public float ShadowStrength;
        }

        private struct Scenario
        {
            public Color Sky;
            public Color Equator;
            public Color Ground;
            public RigLight[] Lights;
        }

        [SerializeField, HideInInspector] private CameraState savedCamera = new CameraState();
        [SerializeField, HideInInspector] private LightingState savedLighting = new LightingState();

        private readonly List<Light> rig = new List<Light>();
        private SimReadyLighting rigBuiltFor = SimReadyLighting.Scene;
        private Camera view;

        public Camera Camera => view != null ? view : view = GetComponent<Camera>();

        /// <summary>The lights the current scenario added (none for <see cref="SimReadyLighting.Scene"/>).</summary>
        public IReadOnlyList<Light> RigLights => rig;

        /// <summary>The colour a solid background clears to.</summary>
        public static Color ColorOf(SimReadyBackground background)
        {
            switch (background)
            {
                case SimReadyBackground.Grey: return new Color(0.42f, 0.43f, 0.45f);
                case SimReadyBackground.Light: return new Color(0.82f, 0.83f, 0.85f);
                case SimReadyBackground.White: return Color.white;
                case SimReadyBackground.Black: return Color.black;
                default: return new Color(0.16f, 0.17f, 0.19f);
            }
        }

        /// <summary>
        /// The scene's environment, or null. With <paramref name="create"/>, one is added to the main
        /// camera (any camera when none is tagged) starting at Scene/Scene, so nothing changes until a
        /// choice is made; null when the scene has no camera.
        /// </summary>
        public static SimReadyEnvironment Find(bool create)
        {
            SimReadyEnvironment found = FindAnyObjectByType<SimReadyEnvironment>();
            if (found != null || !create)
            {
                return found;
            }

            Camera camera = Camera.main != null ? Camera.main : FindAnyObjectByType<Camera>();
            return camera != null ? camera.gameObject.AddComponent<SimReadyEnvironment>() : null;
        }

        private void OnEnable() => Apply();

        private void OnDisable() => DestroyRig();

#if UNITY_EDITOR
        // A change in the Inspector or an Undo: apply it once the change is done (lights cannot be
        // made or destroyed inside OnValidate).
        private void OnValidate() => UnityEditor.EditorApplication.delayCall += () =>
        {
            if (this != null && isActiveAndEnabled)
            {
                Apply();
            }
        };

        // Removed in the Editor: give the scene its camera and lights back. Not when the scene
        // closes or Play Mode starts or stops: the saved scene keeps the choice.
        private void OnDestroy()
        {
            if (!Application.isPlaying && !UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode && gameObject.scene.isLoaded)
            {
                RestoreCamera();
                RestoreLighting();
            }
        }
#endif

        /// <summary>Sets the camera and the lights to <see cref="Background"/> and <see cref="Lighting"/>.</summary>
        public void Apply()
        {
            ApplyBackground();
            ApplyLighting();
        }

        private void ApplyBackground()
        {
            if (Background == SimReadyBackground.Scene)
            {
                RestoreCamera();
                return;
            }

            CaptureCamera();
            if (Background == SimReadyBackground.Sky && RenderSettings.skybox != null)
            {
                Camera.clearFlags = CameraClearFlags.Skybox;
                return;
            }

            Camera.clearFlags = CameraClearFlags.SolidColor;
            Camera.backgroundColor = ColorOf(Background);
        }

        /// <summary>
        /// Saves the scene's camera background and lighting, if not saved yet, so a later choice of
        /// Scene restores them. The Editor window calls it before recording Undo, so an Undo still
        /// knows what to restore.
        /// </summary>
        public void CaptureScene()
        {
            CaptureCamera();
            CaptureLighting();
        }

        private void CaptureCamera()
        {
            if (savedCamera.Captured || Camera == null)
            {
                return;
            }

            savedCamera.ClearFlags = Camera.clearFlags;
            savedCamera.Color = Camera.backgroundColor;
            savedCamera.Captured = true;
        }

        private void CaptureLighting()
        {
            if (savedLighting.Captured)
            {
                return;
            }

            savedLighting.Mode = RenderSettings.ambientMode;
            savedLighting.Sky = RenderSettings.ambientSkyColor;
            savedLighting.Equator = RenderSettings.ambientEquatorColor;
            savedLighting.Ground = RenderSettings.ambientGroundColor;
            savedLighting.Intensity = RenderSettings.ambientIntensity;
            savedLighting.Sun = RenderSettings.sun;
            // The lights a scenario turns off, listed now so an Undo recorded after this knows them.
            savedLighting.TurnedOff.Clear();
            savedLighting.TurnedOff.AddRange(SceneLightsOn());
            savedLighting.Captured = true;
        }

        // The scene's lights that are on, the scenario's own left out.
        private List<Light> SceneLightsOn()
        {
            var on = new List<Light>();
            foreach (Light light in FindObjectsByType<Light>(FindObjectsInactive.Exclude))
            {
                if (light.enabled && !rig.Contains(light) && (light.hideFlags & HideFlags.DontSave) == 0 && light.gameObject.scene == gameObject.scene)
                {
                    on.Add(light);
                }
            }

            return on;
        }

        private void RestoreCamera()
        {
            if (!savedCamera.Captured || Camera == null)
            {
                return;
            }

            Camera.clearFlags = savedCamera.ClearFlags;
            Camera.backgroundColor = savedCamera.Color;
            savedCamera.Captured = false;
        }

        private void ApplyLighting()
        {
            if (Lighting == SimReadyLighting.Scene)
            {
                DestroyRig();
                RestoreLighting();
                return;
            }

            CaptureLighting();
            if (rigBuiltFor != Lighting || rig.Count == 0 || rig.Exists(l => l == null))
            {
                BuildRig(ScenarioOf(Lighting));
            }

            // The scene's lights would add to the scenario's: off while it is on.
            foreach (Light light in SceneLightsOn())
            {
                light.enabled = false;
                if (!savedLighting.TurnedOff.Contains(light))
                {
                    savedLighting.TurnedOff.Add(light);
                }
            }

            Scenario scenario = ScenarioOf(Lighting);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = scenario.Sky;
            RenderSettings.ambientEquatorColor = scenario.Equator;
            RenderSettings.ambientGroundColor = scenario.Ground;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.sun = rig.Count > 0 ? rig[0] : null;
        }

        private void RestoreLighting()
        {
            if (!savedLighting.Captured)
            {
                return;
            }

            foreach (Light light in savedLighting.TurnedOff)
            {
                if (light != null)
                {
                    light.enabled = true;
                }
            }

            RenderSettings.ambientMode = savedLighting.Mode;
            RenderSettings.ambientSkyColor = savedLighting.Sky;
            RenderSettings.ambientEquatorColor = savedLighting.Equator;
            RenderSettings.ambientGroundColor = savedLighting.Ground;
            RenderSettings.ambientIntensity = savedLighting.Intensity;
            RenderSettings.sun = savedLighting.Sun;
            savedLighting.TurnedOff.Clear();
            savedLighting.Captured = false;
            if (RenderSettings.ambientMode == AmbientMode.Skybox)
            {
                DynamicGI.UpdateEnvironment();
            }
        }

        // The scenario's lights: hidden, never saved, made again when the component is enabled.
        private void BuildRig(Scenario scenario)
        {
            DestroyRig();
            for (int i = 0; i < scenario.Lights.Length; i++)
            {
                RigLight spec = scenario.Lights[i];
                var lightObject = new GameObject($"SimReady {Lighting} light {i}") { hideFlags = HideFlags.HideAndDontSave };
                lightObject.transform.rotation = Quaternion.Euler(spec.Euler);
                Light light = lightObject.AddComponent<Light>();
                light.type = LightType.Directional;
                light.color = spec.Color;
                light.intensity = spec.Intensity;
                light.shadows = spec.Shadows;
                light.shadowStrength = spec.ShadowStrength;
                rig.Add(light);
            }

            rigBuiltFor = Lighting;
        }

        private void DestroyRig()
        {
            foreach (Light light in rig)
            {
                if (light == null)
                {
                    continue;
                }

                if (Application.isPlaying)
                {
                    Destroy(light.gameObject);
                }
                else
                {
                    DestroyImmediate(light.gameObject);
                }
            }

            rig.Clear();
            rigBuiltFor = SimReadyLighting.Scene;
        }

        private static Scenario ScenarioOf(SimReadyLighting lighting)
        {
            switch (lighting)
            {
                case SimReadyLighting.Daylight:
                    return new Scenario
                    {
                        Sky = new Color(0.5f, 0.62f, 0.82f),
                        Equator = new Color(0.46f, 0.48f, 0.5f),
                        Ground = new Color(0.26f, 0.23f, 0.2f),
                        Lights = new[]
                        {
                            new RigLight { Euler = new Vector3(58f, -40f, 0f), Color = new Color(1f, 0.95f, 0.85f), Intensity = 1.35f, Shadows = LightShadows.Soft, ShadowStrength = 0.9f },
                        },
                    };
                case SimReadyLighting.Overcast:
                    return new Scenario
                    {
                        Sky = new Color(0.74f, 0.76f, 0.8f),
                        Equator = new Color(0.6f, 0.61f, 0.64f),
                        Ground = new Color(0.38f, 0.38f, 0.4f),
                        Lights = new[]
                        {
                            new RigLight { Euler = new Vector3(80f, -20f, 0f), Color = new Color(0.92f, 0.95f, 1f), Intensity = 0.45f, Shadows = LightShadows.Soft, ShadowStrength = 0.45f },
                        },
                    };
                case SimReadyLighting.Dramatic:
                    return new Scenario
                    {
                        Sky = new Color(0.08f, 0.08f, 0.1f),
                        Equator = new Color(0.05f, 0.05f, 0.06f),
                        Ground = new Color(0.03f, 0.03f, 0.03f),
                        Lights = new[]
                        {
                            new RigLight { Euler = new Vector3(22f, -95f, 0f), Color = new Color(1f, 0.88f, 0.74f), Intensity = 1.6f, Shadows = LightShadows.Hard, ShadowStrength = 1f },
                            new RigLight { Euler = new Vector3(15f, 150f, 0f), Color = new Color(0.6f, 0.74f, 1f), Intensity = 0.9f, Shadows = LightShadows.None, ShadowStrength = 0f },
                        },
                    };
                default: // Studio
                    return new Scenario
                    {
                        Sky = new Color(0.45f, 0.47f, 0.52f),
                        Equator = new Color(0.32f, 0.33f, 0.36f),
                        Ground = new Color(0.16f, 0.16f, 0.17f),
                        Lights = new[]
                        {
                            new RigLight { Euler = new Vector3(45f, -35f, 0f), Color = new Color(1f, 0.97f, 0.92f), Intensity = 1.15f, Shadows = LightShadows.Soft, ShadowStrength = 0.8f },
                            new RigLight { Euler = new Vector3(20f, 100f, 0f), Color = new Color(0.8f, 0.87f, 1f), Intensity = 0.35f, Shadows = LightShadows.None, ShadowStrength = 0f },
                            new RigLight { Euler = new Vector3(25f, 160f, 0f), Color = Color.white, Intensity = 0.6f, Shadows = LightShadows.None, ShadowStrength = 0f },
                        },
                    };
            }
        }
    }
}
