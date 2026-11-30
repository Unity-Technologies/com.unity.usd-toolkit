using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Unity.USDToolkit.Tests
{
    /// <summary>
    /// What a Lit material's surface says beyond its colours and maps reaches the exported
    /// UsdPreviewSurface and comes back on import: alpha clipping and alpha blending read the base
    /// map's alpha, an opaque surface ignores it, and the smoothness map is scaled by Smoothness.
    /// Before, opacity was only ever the base colour's alpha as a constant (a wire-mesh fence
    /// exported as a solid sheet) and roughness was 1 - the map's alpha whatever Smoothness said
    /// (a painted panel at Smoothness 0.5 exported as a mirror).
    /// Each test exports one quad to a text layer, checks what the layer says and imports it again.
    /// </summary>
    public sealed class UsdMaterialSurfaceExportTests
    {
        private string directory;
        private GameObject scene;
        private Material material;
        private Texture2D albedo;
        private Texture2D metallic;
        private Mesh mesh;

        [SetUp]
        public void SetUp()
        {
            // GetRuntimeInfo configures the plugin search path before the native library loads.
            Assume.That(UsdExporter.GetRuntimeInfo().NativeApiVersion, Is.GreaterThanOrEqualTo(19),
                        "needs the material surface entry points (native interface 19)");

            directory = Path.Combine(Path.GetTempPath(), "com.unity.usd-toolkit-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            // Half of the base map is see-through; its alpha is also a usable smoothness map.
            albedo = Checker("surface_albedo", false, new Color32(200, 60, 40, 255), new Color32(200, 60, 40, 0));
            // Metallic in red, smoothness 1 in alpha, as Unity packs it.
            metallic = Checker("surface_metallic", true, new Color32(0, 0, 0, 255), new Color32(255, 0, 0, 255));

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null || UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline == null)
            {
                shader = Shader.Find("Standard");
            }

            Assert.That(shader, Is.Not.Null, "a Lit shader to export from");
            material = new Material(shader) { name = "Surface" };
            SetTexture("_BaseMap", albedo);
            SetTexture("_MainTex", albedo);

            mesh = new Mesh
            {
                name = "Quad",
                vertices = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(1, 1, 0), new Vector3(0, 1, 0) },
                uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) },
                triangles = new[] { 0, 2, 1, 0, 3, 2 }
            };
            mesh.RecalculateNormals();

            scene = new GameObject("Scene");
            var quad = new GameObject("Quad");
            quad.transform.SetParent(scene.transform, false);
            quad.AddComponent<MeshFilter>().sharedMesh = mesh;
            quad.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (UnityEngine.Object made in new UnityEngine.Object[] { scene, material, albedo, metallic, mesh })
            {
                if (made != null)
                {
                    UnityEngine.Object.DestroyImmediate(made);
                }
            }

            if (directory != null && Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public void AnAlphaClippedBaseMapExportsAsACutout()
        {
            Set("_AlphaClip", 1f);  // URP
            Set("_Mode", 1f);       // Built-in Standard: Cutout
            Set("_Cutoff", 0.4f);

            string layer = Export(out string path);
            StringAssert.Contains("inputs:opacity.connect = </Scene/Looks/Material_0/diffuseTexture.outputs:a>", layer,
                                  "opacity reads the base map's alpha");
            StringAssert.Contains("float inputs:opacityThreshold = 0.4", layer, "the cut-off is the threshold");

            using (ImportedStage again = ImportedStage.Import(path))
            {
                Material imported = again.Root.GetComponentInChildren<Renderer>().sharedMaterial;
                Assert.That(imported.IsKeywordEnabled("_ALPHATEST_ON"), Is.True, "alpha clipping is back on");
                Assert.That(imported.GetFloat("_Cutoff"), Is.EqualTo(0.4f).Within(1e-4f));
                Assert.That(MainTexture(imported), Is.Not.Null, "the base map is bound");
            }
        }

        [Test]
        public void AnAlphaBlendedBaseMapExportsItsAlpha()
        {
            Set("_Surface", 1f);    // URP: Transparent
            Set("_Mode", 3f);       // Built-in Standard: Transparent
            SetColor(new Color(1f, 1f, 1f, 0.5f));

            string layer = Export(out string path);
            StringAssert.Contains("inputs:opacity.connect = </Scene/Looks/Material_0/diffuseTexture.outputs:a>", layer,
                                  "opacity reads the base map's alpha");
            StringAssert.DoesNotContain("opacityThreshold", layer, "a blend has no cut-off");
            StringAssert.Contains("float4 inputs:scale = (1, 1, 1, 0.5)", layer, "the base colour's alpha scales the map's");

            using (ImportedStage again = ImportedStage.Import(path))
            {
                Material imported = again.Root.GetComponentInChildren<Renderer>().sharedMaterial;
                Assert.That(imported.renderQueue, Is.EqualTo((int)UnityEngine.Rendering.RenderQueue.Transparent),
                            "the material blends again");
                Assert.That(BaseColor(imported).a, Is.EqualTo(0.5f).Within(1e-3f), "with the base colour's alpha");
            }
        }

        [Test]
        public void AnOpaqueSurfaceIgnoresItsAlpha()
        {
            // The alpha of an opaque Lit material is not drawn: neither the map's nor the colour's.
            SetColor(new Color(1f, 1f, 1f, 0.3f));

            string layer = Export(out string path);
            StringAssert.DoesNotContain("inputs:opacity.connect", layer, "opacity is not connected");
            StringAssert.Contains("float inputs:opacity = 1", layer, "and is 1");
            StringAssert.DoesNotContain("opacityThreshold", layer);

            using (ImportedStage again = ImportedStage.Import(path))
            {
                Material imported = again.Root.GetComponentInChildren<Renderer>().sharedMaterial;
                Assert.That(imported.renderQueue, Is.LessThan((int)UnityEngine.Rendering.RenderQueue.AlphaTest),
                            "the material is opaque again");
            }
        }

        [Test]
        public void SmoothnessScalesThePackedMap()
        {
            SetTexture("_MetallicGlossMap", metallic);
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            string scale = material.HasProperty("_Smoothness") ? "_Smoothness" : "_GlossMapScale";
            material.SetFloat(scale, 0.5f);

            string layer = Export(out string path);
            // roughness = 1 - alpha * 0.5; without the scale a map with alpha 1 exported as a mirror.
            StringAssert.Contains("float4 inputs:scale = (1, 1, 1, -0.5)", layer, "roughness scale a = -Smoothness");
            StringAssert.Contains("float4 inputs:bias = (0, 0, 0, 1)", layer);

            using (ImportedStage again = ImportedStage.Import(path))
            {
                Material imported = again.Root.GetComponentInChildren<Renderer>().sharedMaterial;
                Assert.That(imported.GetTexture("_MetallicGlossMap"), Is.Not.Null, "the packed map is bound");
                string importedScale = imported.HasProperty("_Smoothness") ? "_Smoothness" : "_GlossMapScale";
                Assert.That(imported.GetFloat(importedScale), Is.EqualTo(0.5f).Within(1e-4f), "Smoothness is back");
            }
        }

        [Test]
        public void SmoothnessFromTheBaseMapAlphaExportsThatAlpha()
        {
            if (!material.HasProperty("_SmoothnessTextureChannel") || !material.HasProperty("_Smoothness"))
            {
                Assert.Ignore($"{material.shader.name} has no smoothness source setting.");
            }

            material.SetFloat("_SmoothnessTextureChannel", 1f);
            material.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            material.SetFloat("_Smoothness", 0.25f);

            string layer = Export(out string path);
            StringAssert.Contains("inputs:roughness.connect = </Scene/Looks/Material_0/roughnessTexture.outputs:a>", layer,
                                  "roughness reads a texture's alpha");
            StringAssert.Contains("float4 inputs:scale = (1, 1, 1, -0.25)", layer, "scaled by Smoothness");
            StringAssert.DoesNotContain("metallicTexture", layer, "there is no metallic map");

            using (ImportedStage again = ImportedStage.Import(path))
            {
                Material imported = again.Root.GetComponentInChildren<Renderer>().sharedMaterial;
                if (!imported.HasProperty("_SmoothnessTextureChannel"))
                {
                    Assert.Ignore($"{imported.shader.name} has no smoothness source setting.");
                }

                Assert.That(imported.GetFloat("_SmoothnessTextureChannel"), Is.EqualTo(1f), "the base map's alpha again");
                Assert.That(imported.GetFloat("_Smoothness"), Is.EqualTo(0.25f).Within(1e-4f), "Smoothness is back");
                Assert.That(imported.GetTexture("_MetallicGlossMap"), Is.Null, "no metallic map appeared");
            }
        }

        [Test]
        public void AClipAtZeroExportsAsAnOpaqueSurface()
        {
            // Alpha clipping at 0 discards nothing. Written as a cut-out it had an opacity
            // connection and no threshold, which reads as a blend.
            Set("_AlphaClip", 1f);  // URP
            Set("_Mode", 1f);       // Built-in Standard: Cutout
            Set("_Cutoff", 0f);

            string layer = Export(out string path);
            StringAssert.DoesNotContain("inputs:opacity.connect", layer, "opacity is not connected");
            StringAssert.Contains("float inputs:opacity = 1", layer, "and is 1");
            StringAssert.DoesNotContain("opacityThreshold", layer);

            using (ImportedStage again = ImportedStage.Import(path))
            {
                Material imported = again.Root.GetComponentInChildren<Renderer>().sharedMaterial;
                Assert.That(imported.renderQueue, Is.LessThan((int)UnityEngine.Rendering.RenderQueue.AlphaTest),
                            "the material is opaque again");
            }
        }

        [Test]
        public void TheMaterialXFlavourKeepsABlendedBaseMap()
        {
            // The import reads the MaterialX network before the UsdPreviewSurface beside it, and
            // its opacity is a node graph on the base map's alpha: read as a constant it was 1.
            Set("_Surface", 1f);    // URP: Transparent
            Set("_Mode", 3f);       // Built-in Standard: Transparent
            SetColor(new Color(1f, 1f, 1f, 0.5f));

            string layer = Export(out string path, UsdExportMaterialFlavors.MaterialX);
            StringAssert.Contains("ND_extract_color4", layer, "the MaterialX opacity reads the base map's alpha");

            using (ImportedStage again = ImportedStage.Import(path))
            {
                Material imported = again.Root.GetComponentInChildren<Renderer>().sharedMaterial;
                Assert.That(imported.renderQueue, Is.EqualTo((int)UnityEngine.Rendering.RenderQueue.Transparent),
                            "the material blends again");
                Assert.That(BaseColor(imported).a, Is.EqualTo(0.5f).Within(1e-3f), "with the base colour's alpha");
                Assert.That(MainTexture(imported), Is.Not.Null, "the base map is bound");
            }
        }

        [Test]
        public void TheMaterialXFlavourKeepsACutout()
        {
            // standard_surface has no threshold; it comes from the UsdPreviewSurface beside it.
            Set("_AlphaClip", 1f);  // URP
            Set("_Mode", 1f);       // Built-in Standard: Cutout
            Set("_Cutoff", 0.4f);

            Export(out string path, UsdExportMaterialFlavors.MaterialX);

            using (ImportedStage again = ImportedStage.Import(path))
            {
                Material imported = again.Root.GetComponentInChildren<Renderer>().sharedMaterial;
                Assert.That(imported.IsKeywordEnabled("_ALPHATEST_ON"), Is.True, "alpha clipping is back on");
                Assert.That(imported.GetFloat("_Cutoff"), Is.EqualTo(0.4f).Within(1e-4f));
            }
        }

        [TestCase(UsdExportMaterialFlavors.OmniPbr)]
        [TestCase(UsdExportMaterialFlavors.MaterialX)]
        public void AFlavourKeepsSmoothnessFromTheBaseMapAlpha(UsdExportMaterialFlavors flavour)
        {
            if (!material.HasProperty("_SmoothnessTextureChannel") || !material.HasProperty("_Smoothness"))
            {
                Assert.Ignore($"{material.shader.name} has no smoothness source setting.");
            }

            // Neither flavour has an input for smoothness in the base map's alpha, so it is read
            // from the UsdPreviewSurface beside it, as the packed map is.
            material.SetFloat("_SmoothnessTextureChannel", 1f);
            material.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            material.SetFloat("_Smoothness", 0.25f);

            Export(out string path, flavour);

            using (ImportedStage again = ImportedStage.Import(path))
            {
                Material imported = again.Root.GetComponentInChildren<Renderer>().sharedMaterial;
                if (!imported.HasProperty("_SmoothnessTextureChannel"))
                {
                    Assert.Ignore($"{imported.shader.name} has no smoothness source setting.");
                }

                Assert.That(imported.GetFloat("_SmoothnessTextureChannel"), Is.EqualTo(1f), "the base map's alpha again");
                Assert.That(imported.GetFloat("_Smoothness"), Is.EqualTo(0.25f).Within(1e-4f), "Smoothness is back");
            }
        }

        private string Export(out string path, UsdExportMaterialFlavors flavours = UsdExportMaterialFlavors.None)
        {
            path = Path.Combine(directory, "surface.usda");
            UsdExporter.ExportGameObjectWithResult(
                scene, path, new UsdExportOptions { ExportTextures = true, MaterialFlavors = flavours });
            Assert.That(File.Exists(path), Is.True, "the layer was written");
            return File.ReadAllText(path);
        }

        private void Set(string property, float value)
        {
            if (material.HasProperty(property))
            {
                material.SetFloat(property, value);
            }
        }

        private void SetTexture(string property, Texture texture)
        {
            if (material.HasProperty(property))
            {
                material.SetTexture(property, texture);
            }
        }

        private void SetColor(Color color)
        {
            foreach (string property in new[] { "_BaseColor", "_Color" })
            {
                if (material.HasProperty(property))
                {
                    material.SetColor(property, color);
                }
            }
        }

        private static Color BaseColor(Material source)
        {
            return source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor") : source.GetColor("_Color");
        }

        private static Texture MainTexture(Material source)
        {
            return source.HasProperty("_BaseMap") ? source.GetTexture("_BaseMap") : source.GetTexture("_MainTex");
        }

        private static Texture2D Checker(string name, bool linear, Color32 a, Color32 b)
        {
            var texture = new Texture2D(8, 8, TextureFormat.RGBA32, false, linear) { name = name };
            var pixels = new Color32[64];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = (i % 8) < 4 ? a : b;
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }
    }
}
