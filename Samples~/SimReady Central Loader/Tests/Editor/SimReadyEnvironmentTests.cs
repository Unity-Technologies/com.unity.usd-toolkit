using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Unity.USDToolkit.Samples.SimReadyCentral.Tests
{
    /// <summary>The background and lighting scenarios, and giving the scene its own back.</summary>
    public sealed class SimReadyEnvironmentTests
    {
        private static readonly Color SceneBackground = new Color(0.3f, 0.2f, 0.1f);
        private static readonly Color SceneSky = new Color(0.9f, 0.1f, 0.1f);

        private Camera camera;
        private Light sceneLight;

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            camera = new GameObject("Camera", typeof(Camera)).GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.Depth;
            camera.backgroundColor = SceneBackground;
            sceneLight = new GameObject("Light", typeof(Light)).GetComponent<Light>();
            sceneLight.type = LightType.Directional;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientSkyColor = SceneSky;
        }

        [Test]
        public void AddingItChangesNothing()
        {
            var environment = camera.gameObject.AddComponent<SimReadyEnvironment>();
            Assert.That(environment.Background, Is.EqualTo(SimReadyBackground.Scene));
            Assert.That(environment.Lighting, Is.EqualTo(SimReadyLighting.Scene));
            Assert.That(camera.clearFlags, Is.EqualTo(CameraClearFlags.Depth));
            Assert.That(sceneLight.enabled, Is.True);
            Assert.That(environment.RigLights, Is.Empty);
        }

        [Test]
        public void ABackgroundSetsTheCameraAndSceneRestoresIt()
        {
            var environment = camera.gameObject.AddComponent<SimReadyEnvironment>();
            environment.Background = SimReadyBackground.White;
            environment.Apply();
            Assert.That(camera.clearFlags, Is.EqualTo(CameraClearFlags.SolidColor));
            Assert.That(camera.backgroundColor, Is.EqualTo(Color.white));

            environment.Background = SimReadyBackground.Black;
            environment.Apply();
            Assert.That(camera.backgroundColor, Is.EqualTo(Color.black));

            environment.Background = SimReadyBackground.Scene;
            environment.Apply();
            Assert.That(camera.clearFlags, Is.EqualTo(CameraClearFlags.Depth));
            Assert.That(camera.backgroundColor, Is.EqualTo(SceneBackground));
        }

        [TestCase(SimReadyLighting.Studio, 3)]
        [TestCase(SimReadyLighting.Daylight, 1)]
        [TestCase(SimReadyLighting.Overcast, 1)]
        [TestCase(SimReadyLighting.Dramatic, 2)]
        public void AScenarioReplacesTheSceneLightsAndSceneRestoresThem(SimReadyLighting lighting, int lights)
        {
            var environment = camera.gameObject.AddComponent<SimReadyEnvironment>();
            environment.Lighting = lighting;
            environment.Apply();
            Assert.That(sceneLight.enabled, Is.False, "the scene's light is off under a scenario");
            Assert.That(environment.RigLights.Count, Is.EqualTo(lights));
            Assert.That(RenderSettings.ambientMode, Is.EqualTo(AmbientMode.Trilight));
            Assert.That(RenderSettings.sun, Is.EqualTo(environment.RigLights[0]));

            environment.Lighting = SimReadyLighting.Scene;
            environment.Apply();
            Assert.That(sceneLight.enabled, Is.True);
            Assert.That(environment.RigLights, Is.Empty);
            Assert.That(RenderSettings.ambientMode, Is.EqualTo(AmbientMode.Flat));
            Assert.That(RenderSettings.ambientSkyColor, Is.EqualTo(SceneSky));
        }

        [Test]
        public void SwitchingScenariosKeepsWhatTheSceneHad()
        {
            var environment = camera.gameObject.AddComponent<SimReadyEnvironment>();
            foreach (SimReadyLighting lighting in new[] { SimReadyLighting.Studio, SimReadyLighting.Dramatic, SimReadyLighting.Overcast, SimReadyLighting.Scene })
            {
                environment.Lighting = lighting;
                environment.Apply();
            }

            Assert.That(sceneLight.enabled, Is.True);
            Assert.That(RenderSettings.ambientSkyColor, Is.EqualTo(SceneSky));
        }

        [Test]
        public void UndoRestoresTheScene()
        {
            var environment = camera.gameObject.AddComponent<SimReadyEnvironment>();
            // As the Editor window does it.
            environment.CaptureScene();
            Undo.RecordObject(environment, "Set SimReady lighting");
            environment.Lighting = SimReadyLighting.Studio;
            environment.Background = SimReadyBackground.Grey;
            environment.Apply();
            Undo.FlushUndoRecordObjects();
            Assert.That(sceneLight.enabled, Is.False);

            Undo.PerformUndo();
            environment.Apply(); // OnValidate applies it on the next Editor update
            Assert.That(environment.Lighting, Is.EqualTo(SimReadyLighting.Scene));
            Assert.That(sceneLight.enabled, Is.True, "the undone choice still knows the light it turned off");
            Assert.That(camera.clearFlags, Is.EqualTo(CameraClearFlags.Depth));
            Assert.That(RenderSettings.ambientSkyColor, Is.EqualTo(SceneSky));
        }

        [Test]
        public void RemovingItRestoresTheScene()
        {
            var environment = camera.gameObject.AddComponent<SimReadyEnvironment>();
            environment.Lighting = SimReadyLighting.Daylight;
            environment.Background = SimReadyBackground.Light;
            environment.Apply();
            Light rig = environment.RigLights[0];

            Object.DestroyImmediate(environment);
            Assert.That(sceneLight.enabled, Is.True);
            Assert.That(camera.clearFlags, Is.EqualTo(CameraClearFlags.Depth));
            Assert.That(rig == null, Is.True, "the scenario's lights go with it");
        }
    }
}
