using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Unity.USDToolkit.Tests
{
    /// <summary>
    /// The payload carries MaterialX's shader sources beside its libraries, a few C headers among
    /// them (stdlib/genosl/include). Unity imports a C or C++ source file as a plugin, and an
    /// IL2CPP build takes every one that is enabled for its target as source to compile. The same
    /// header ships once in each platform's folder, and IL2CPP stops on two source plugins of one
    /// name, so a player could not be built with IL2CPP. These files are data: the build
    /// postprocessor copies the payload tree into the player. None may be a plugin of any platform.
    /// </summary>
    public sealed class UsdPayloadSourcePluginTests
    {
        static readonly string[] k_SourceExtensions = { ".h", ".hpp", ".c", ".cc", ".cpp", ".m", ".mm" };

        static readonly BuildTarget[] k_Players =
        {
            BuildTarget.StandaloneWindows64,
            BuildTarget.StandaloneOSX,
            BuildTarget.StandaloneLinux64,
        };

        [Test]
        public void NoSourceFileInThePayloadIsBuiltIntoAPlayer()
        {
            PackageInfo package = PackageInfo.FindForAssembly(typeof(UsdImporter).Assembly);
            Assert.That(package, Is.Not.Null, "the package of Unity.USDToolkit was not found");

            string plugins = Path.Combine(package.resolvedPath, "Runtime", "Plugins");
            Assert.That(Directory.Exists(plugins), Is.True, plugins + " is missing");

            var enabled = new List<string>();
            foreach (string file in Directory.GetFiles(plugins, "*", SearchOption.AllDirectories))
            {
                if (Array.IndexOf(k_SourceExtensions, Path.GetExtension(file).ToLowerInvariant()) < 0)
                    continue;

                string relative = file.Substring(package.resolvedPath.Length).Replace('\\', '/').TrimStart('/');
                string assetPath = package.assetPath + "/" + relative;

                // Not imported as a plugin at all: nothing hands it to a build.
                var importer = AssetImporter.GetAtPath(assetPath) as PluginImporter;
                if (importer == null)
                    continue;

                if (importer.GetCompatibleWithAnyPlatform() || importer.GetCompatibleWithEditor())
                {
                    enabled.Add(assetPath);
                    continue;
                }

                foreach (BuildTarget player in k_Players)
                {
                    if (importer.GetCompatibleWithPlatform(player))
                    {
                        enabled.Add(assetPath + " (" + player + ")");
                        break;
                    }
                }
            }

            Assert.That(enabled, Is.Empty,
                "source files in the payload are enabled as plugins, so an IL2CPP build compiles them and " +
                "stops on the name each platform folder repeats. Give their .meta a PluginImporter with " +
                "every platform off:\n" + string.Join("\n", enabled));
        }
    }
}
