using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityFab.Bridge.Tests
{
    public sealed class FabBrowserTests
    {
        [Test]
        public void LegacyNormalConversionOnlyInvertsGreen()
        {
            var pixels = new[] { new Color32(12, 0, 34, 56), new Color32(78, 127, 90, 255) };
            FabTextures.FlipGreen(pixels);
            Assert.AreEqual(new Color32(12, 255, 34, 56), pixels[0]);
            Assert.AreEqual(new Color32(78, 128, 90, 255), pixels[1]);
        }

        [Test]
        public void WindowUsesCurrentTitleWithoutMenuCommand()
        {
            var window = ScriptableObject.CreateInstance<FabWindow>();
            try { Assert.AreEqual("UnityFabBridge", window.titleContent.text); }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        [TestCase("{}")]
        [TestCase("{'licenses':[]}")]
        [TestCase("{'licenses':[null]}")]
        [TestCase("{'licenses':[{'name':'Personal','slug':'personal','isFree':'true'}]}")]
        [TestCase("{'licenses':[{'name':'Professional','slug':'professional','isFree':false}]}")]
        [TestCase("{'licenses':[{'name':'Unknown','slug':'other','isFree':true}]}")]
        public void RejectsUnverifiedDownloads(string json) =>
            Assert.Throws<InvalidOperationException>(() => FabOnlineBrowser.LicensePrompt(JObject.Parse(json)));

        [Test]
        public void MixedLicensePromptNamesBothChoices()
        {
            var data = JObject.Parse("{'licenses':[{'name':'Personal','slug':'personal','isFree':true}]}");
            Assert.IsNull(FabOnlineBrowser.LicensePrompt(data));
            ((JArray)data["licenses"]).Add(JObject.Parse("{'name':'Professional','slug':'professional','isFree':false}"));
            var prompt = FabOnlineBrowser.LicensePrompt(data);
            StringAssert.Contains("Free: Personal", prompt);
            StringAssert.Contains("Paid: Professional", prompt);
        }

        private static FabAssetGrid<string> MakeGrid(bool multiSelect = false)
        {
            var grid = new FabAssetGrid<string>(108, item => item, _ => "Plants", _ => null,
                item => (null, item), _ => { }, _ => { }, _ => true, _ => { }, _ => { }, multiSelect);
            grid.SetItems(new[] { "Fern", "Pine" });
            return grid;
        }

        [Test]
        public void ShiftSelectsVisibleRangeInBothDirectionsAndKeepsAnchor()
        {
            var grid = MakeGrid(true);
            grid.SetItems(new[] { "A", "B", "C", "D", "E" });
            grid.Choose("D", false, false);
            grid.Choose("A", true, false);
            CollectionAssert.AreEquivalent(new[] { "A", "B", "C", "D" }, grid.Selection);
            grid.SetSize(64);
            grid.Choose("C", true, false);
            CollectionAssert.AreEquivalent(new[] { "C", "D" }, grid.Selection);
            grid.Choose("E", true, false);
            CollectionAssert.AreEquivalent(new[] { "D", "E" }, grid.Selection);
            grid.SetItems(new[] { "E" });
            CollectionAssert.AreEquivalent(new[] { "E" }, grid.Selection);
        }

        [Test]
        public void CtrlTogglesSelectionAndPlainClickResetsIt()
        {
            var grid = MakeGrid(true);
            grid.Choose("Fern", false, false);
            grid.Choose("Pine", false, true);
            Assert.AreEqual(2, grid.Selection.Count);
            grid.Choose("Fern", false, true);
            CollectionAssert.AreEquivalent(new[] { "Pine" }, grid.Selection);
            grid.Choose("Fern", false, false);
            CollectionAssert.AreEquivalent(new[] { "Fern" }, grid.Selection);
        }

        [Test]
        public void TierRangeAndSingleLevelKeepTheOriginalQualityNumbers()
        {
            var all = new FabImportOptions(512, FabImportOptions.KeepLods).WithSource(FabSource.Tiers);
            var range = new FabImportOptions(512, FabImportOptions.LodRange, 1, 2, FabSource.Tiers);
            CollectionAssert.AreEqual(new[] { FabSource.Raw, FabSource.High, FabSource.Medium, FabSource.Low },
                FabTiers.Levels(all).Select(i => FabTiers.Sources[i]));
            CollectionAssert.AreEqual(new[] { FabSource.High, FabSource.Medium },
                FabTiers.Levels(range).Select(i => FabTiers.Sources[i]));
            Assert.AreEqual(FabSource.Low, FabTiers.Primary(new FabImportOptions(4096, 3).WithSource(FabSource.Tiers)));
            Assert.AreEqual(FabSource.Raw, FabTiers.Primary(new FabImportOptions(512, 0).WithSource(FabSource.Raw)));
            Assert.AreEqual(FabSource.Raw, FabTiers.Primary(new FabImportOptions(8192, -2)));
            Assert.AreNotEqual(range.LodKey, range.WithSource(FabSource.Auto).LodKey);
            Assert.AreNotEqual(all.WithSource(FabSource.Raw).Key, all.WithSource(FabSource.High).Key);
        }

        [Test]
        public void ExplicitQualityNeverUsesTheNextBestArchive()
        {
            JObject File(string name) => new JObject { ["name"] = name, ["downloadUrl"] = "https://example.org/" + name };
            var files = new JArray(File("rock_low.zip"), File("rock_mid.zip"), File("rock_HIGH.zip"));
            Assert.IsNull(FabOnlineClient.ChooseFile(files, FabSource.Raw, false));
            Assert.AreEqual("rock_mid.zip", (string)FabOnlineClient.ChooseFile(files, FabSource.Medium, false)["name"]);
            files.Add(File("rock_raw.zip"));
            Assert.AreEqual("rock_raw.zip", (string)FabOnlineClient.ChooseFile(files, FabSource.Raw, false)["name"]);
        }

        [Test]
        public void RecycledRowChangesHeightWhenSwitchingBetweenGridAndList()
        {
            var grid = MakeGrid();
            var row = grid.View.makeItem();
            foreach (int size in new[] { 108, 64, 192, 64 })
            {
                grid.SetSize(size);
                grid.View.bindItem(row, 0);
                Assert.That(row.style.height.value.value, Is.EqualTo(size == 64 ? 24 : size + 12));
                Assert.That(row[0].ClassListContains("fab-list-item"), Is.EqualTo(size == 64));
                grid.View.unbindItem(row, 0);
            }
        }

        [Test]
        public void RecycledCardRebindsSelectionTitleAndTooltip()
        {
            var grid = MakeGrid();
            grid.SetSize(64);
            grid.SetSelection("Fern");
            var row = grid.View.makeItem();
            grid.View.bindItem(row, 0);
            Assert.IsTrue(row[0].ClassListContains("fab-card-selected"));
            grid.View.unbindItem(row, 0);
            grid.View.bindItem(row, 1);
            Assert.IsFalse(row[0].ClassListContains("fab-card-selected"));
            Assert.AreEqual("Pine", row[0].Q<Label>(className: "fab-card-title").text);
            StringAssert.DoesNotContain("Fern", row[0].tooltip);
        }

        [Test]
        public void FeedbackReplacesDownloadControlsAndClearsAfterCompletion()
        {
            var status = new FabFeedback();
            var action = status.View.Q<Button>("fab-status-action");
            var progress = status.View.Q<ProgressBar>();
            status.Show("Downloading", button: "Cancel", onClick: () => { }, working: true, fraction: .25f);
            Assert.AreEqual("Cancel", action.text);
            Assert.AreEqual(25, progress.value);
            status.Show("Canceled", button: "Retry", onClick: () => { });
            Assert.AreEqual("Retry", action.text);
            Assert.AreEqual(DisplayStyle.None, progress.style.display.value);
            status.Show("");
            Assert.AreEqual(DisplayStyle.None, status.View.style.display.value);
            Assert.AreEqual(DisplayStyle.None, action.style.display.value);
        }

        [Test]
        public void RetryRejectsAClosedScene()
        {
            if (FabImporter.Pipeline == null)
                Assert.Ignore("A supported render pipeline is required.");
            var scene = EditorSceneManager.NewPreviewScene();
            var target = new FabDrop.Target(scene, Vector3.zero, null);
            try { target.Validate(); }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
            Assert.Throws<InvalidOperationException>(target.Validate);
        }

        [Test]
        public void LocalTitleDistinguishesDownloadTiersWithoutRenamingThePrefab()
        {
            var asset = new FabAsset { Title = "Rock", ModelPath = "rock_High.fbx" };
            Assert.AreEqual("Rock", FabWindow.LocalTitle(asset));
            asset.OnlineListingId = Guid.NewGuid().ToString("N");
            Assert.AreEqual("Rock (High)", FabWindow.LocalTitle(asset));
            asset.ModelPath = "rock_Mid.fbx";
            Assert.AreEqual("Rock (Mid)", FabWindow.LocalTitle(asset));
            Assert.AreEqual("Rock", asset.Title);
        }

        [Test]
        public void RangeAndSingleLevelHaveSeparatePrefabKeys()
        {
            var range = new FabImportOptions(1024, FabImportOptions.LodRange, 1, 2);
            Assert.AreNotEqual(range.Key, new FabImportOptions(1024, 1).Key);
            Assert.AreNotEqual(range.Key, new FabImportOptions(1024, FabImportOptions.LodRange, 0, 2).Key);
            Assert.AreNotEqual(range.Key, new FabImportOptions(2048, FabImportOptions.LodRange, 1, 2).Key);
        }
    }
}
