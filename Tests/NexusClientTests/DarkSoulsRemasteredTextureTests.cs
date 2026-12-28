using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nexus.Client.Games.DataDriven;
using NUnit.Framework;

namespace NexusClientTests
{
	/// <summary>Exercises the TPUP layout against synthetic game directories and packed-container names.</summary>
	[TestFixture]
	public class DarkSoulsRemasteredTextureTests
	{
		private string _root;

		/// <summary>Creates a game inventory without shipping any game files.</summary>
		[SetUp]
		public void CreateGameFiles()
		{
			_root = Path.Combine(Path.GetTempPath(), "NMM-DSR-" + Guid.NewGuid().ToString("N"));
			foreach (string name in new[] { "DarkSoulsRemastered.exe", @"map\m10\m10_0000.tpfbhd", @"map\m10\m10_0000.tpfbdt", @"obj\o0100.objbnd.dcx" })
			{
				string file = Path.Combine(_root, name);
				Directory.CreateDirectory(Path.GetDirectoryName(file));
				File.WriteAllBytes(file, new byte[0]);
			}
		}

		/// <summary>Removes the test-owned synthetic directory.</summary>
		[TearDown]
		public void RemoveGameFiles()
		{
			Directory.Delete(_root, true);
		}

		/// <summary>Preserves TPUP's container and texture names across download variants.</summary>
		[TestCase("")]
		[TestCase(@"Texture Override\")]
		[TestCase(@"DSR 2020\Texture Override\")]
		public void Map_PreservesContainerPaths(string prefix)
		{
			string[] expected = { @"map\m10\m10_0000\stone.dds", @"obj\o0100\wood.dds2" };
			var plan = Map(expected.Select(path => prefix + path).Concat(new[] { "readme.txt" }).ToArray());
			Assert.That(plan.Select(file => file.Value), Is.EqualTo(expected));
			Assert.That(plan.Select(file => file.Key), Is.EqualTo(expected.Select(path => prefix + path)));
		}

		/// <summary>Refuses duplicate texture slots, multiple roots and executable or packed content.</summary>
		[TestCase(@"map\m10\m10_0000\STONE.dds2")]
		[TestCase(@"alt\map\m10\m10_0000\wood.dds")]
		[TestCase(@"obj\o0100.objbnd.dcx")]
		[TestCase(@"obj\..\DSR-TPUP.exe")]
		[TestCase(@"obj\unknown\wood.dds")]
		[TestCase(@"obj\unknown\wood.png")]
		[TestCase(@"map\..\desktop.ini")]
		[TestCase(@"map\m10\m10_0000\desktop.ini.bak")]
		public void Map_RejectsIncompatiblePayload(string incompatible)
		{
			Assert.Throws<InvalidDataException>(() => Map(@"map\m10\m10_0000\stone.dds", incompatible));
		}

		/// <summary>Skips Windows folder metadata at the archive root and inside a wrapped pack.</summary>
		[TestCase("desktop.ini")]
		[TestCase(@"DSR_REFRESH_STYLIZED\Texture Override\map\m10\m10_0000\DESKTOP.INI")]
		public void Map_DesktopIni_DeploysOnlyTextures(string folderMetadata)
		{
			const string texture = @"map\m10\m10_0000\stone.dds";
			var plan = Map(@"DSR_REFRESH_STYLIZED\Texture Override\" + texture, folderMetadata);
			Assert.That(plan.Select(file => file.Value), Is.EqualTo(new[] { texture }));
		}

		/// <summary>Leaves a PNG in the archive while installing the DDS inputs stock TPUP can apply.</summary>
		[Test]
		public void Map_PngInKnownContainer_DeploysDdsOnly()
		{
			var plan = Map(@"map\m10\m10_0000\stone.dds", @"map\m10\m10_0000\insect.png");
			Assert.That(plan.Select(file => file.Value), Is.EqualTo(new[] { @"map\m10\m10_0000\stone.dds" }));
		}

		/// <summary>A PNG alone cannot install a texture through stock TPUP.</summary>
		[Test]
		public void Map_PngOnly_RejectsPackWithoutDds()
		{
			Assert.Throws<InvalidDataException>(() => Map(@"map\m10\m10_0000\insect.png"));
		}

		/// <summary>Uses the executable volume for tools and keeps the tool root outside the game directory.</summary>
		[TestCase(@"G:\SteamLibrary\steamapps\common\DARK SOULS REMASTERED", @"G:\Games\NMMCE\DarkSoulsRemastered\Tools")]
		[TestCase(@"G:\Games\NMMCE\DarkSoulsRemastered", null)]
		[TestCase(@"Dark Souls Remastered", null)]
		public void ToolRoot_PrefersGameDriveOutsideGame(string gameRoot, string expectedRoot)
		{
			Assert.That(DarkSoulsRemasteredTool.GetGameDriveToolsRoot(gameRoot), Is.EqualTo(expectedRoot));
		}

		/// <summary>Missing artwork permits game discovery while unsafe filenames and missing category files remain errors.</summary>
		[TestCase("iconPath", "missing.ico", true)]
		[TestCase("iconPath", "outside/missing.ico", false)]
		[TestCase("categoriesPath", "missing.xml", false)]
		public void Definition_RequiresSafeFilenamesAndAllowsMissingArtwork(string property, string file, bool registers)
		{
			string definitionPath = Path.Combine(_root, "game.json");
			File.WriteAllText(definitionPath, @"{
  ""schemaVersion"": 2,
  ""modeId"": ""TextureExample"",
  ""name"": ""Texture Example"",
  ""behaviorProfile"": ""generic"",
  ""gameExecutables"": [""Example.exe""],
  ""discovery"": { ""stores"": [{ ""store"": ""Steam"", ""id"": ""570940"", ""installFolderName"": ""Example"" }] },
  ""resources"": { """ + property + @""": """ + file + @""" }
}");
			var result = new GameModeDefinitionLoader().LoadFromPath(definitionPath);
			Assert.That(result.Definitions.Select(definition => definition.ModeId),
				Is.EqualTo(registers ? new[] { "TextureExample" } : new string[0]));
			Assert.That(result.Issues.Single(issue => issue.PropertyPath == "resources." + property).Severity,
				Is.EqualTo(registers ? GameModeDefinitionIssueSeverity.Warning : GameModeDefinitionIssueSeverity.Error));
		}

		/// <summary>Requires the paired data file to be considered when protecting map texture containers.</summary>
		[Test]
		public void Catalog_TracksContainerPairAndBackups()
		{
			string header = @"map\m10\m10_0000.tpfbhd";
			File.WriteAllBytes(Path.Combine(_root, header + ".tpupbak"), new byte[0]);
			var catalog = DarkSoulsRemasteredGameFiles.Read(_root);
			Assert.That(catalog.Containers[@"map\m10\m10_0000"], Is.EquivalentTo(new[] { header, @"map\m10\m10_0000.tpfbdt" }));
			Assert.That(catalog.Backups, Is.EquivalentTo(new[] { header }));
		}

		/// <summary>Uses the same mapper for synthetic files as the native installer.</summary>
		private IReadOnlyList<KeyValuePair<string, string>> Map(params string[] files)
		{
			return DataDrivenDarkSoulsRemasteredGameMode.MapTextures(
				files.Select(path => new KeyValuePair<string, string>(path, null)), _root);
		}
	}
}
