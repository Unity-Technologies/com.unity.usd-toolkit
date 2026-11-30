using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity.USDToolkit.Tests
{
    /// <summary>
    /// Whether the package runs at all is decided in one place, UsdNative.IsSupportedPlatform, and
    /// everything else asks it first. It used to be a compile-time test that needed the UNITY_64
    /// define on Windows and Linux; Unity 7 dropped that define, and every import and export then
    /// threw PlatformNotSupportedException in an Editor the payload loads in. The desktop Editors
    /// the payload ships for must report themselves supported, whatever the Editor defines.
    /// </summary>
    public sealed class UsdRuntimeInfoTests
    {
        [Test]
        [UnityPlatform(RuntimePlatform.WindowsEditor, RuntimePlatform.OSXEditor, RuntimePlatform.LinuxEditor)]
        public void TheDesktopEditorIsASupportedPlatform()
        {
            UsdRuntimeInfo runtime = UsdExporter.GetRuntimeInfo();

            Assert.That(runtime.IsSupportedPlatform, Is.True,
                "the Editor on " + Application.platform + " is not reported as supported");
            Assert.That(runtime.NativeApiVersion, Is.GreaterThan(0),
                "the native plugin did not answer: " + runtime);
        }
    }
}
