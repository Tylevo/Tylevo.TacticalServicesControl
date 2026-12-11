using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Loaders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Bundles;
using SPTarkov.Server.Core.Services.Server;
using Path = System.IO.Path;

namespace SamSWAT.FireSupport.ArysReloaded;

/// <summary>
/// The Fulton kit ships without an asset bundle: the item borrows the military battery's model and
/// the plugin shows the authored kit when it is dropped. Once the kit's own loot bundle has been
/// built (extras/fulton-assets/kit-bundle) and copied to <c>bundles/raidops/fulton_kit_loot.bundle</c>
/// in this mod's folder, it is registered here and the item uses it, inventory icon included.
/// It is not listed in bundles.json: SPT logs an error for every listed bundle that is missing.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class FultonKitBundleService(
	ISptLogger<FultonKitBundleService> logger,
	TemplateTable templateTable,
	BundleLoader bundleLoader,
	BundleHashCacheService bundleHashCache)
{
	public const string BundleKey = "raidops/fulton_kit_loot.bundle";
	private static readonly List<string> DependencyKeys = ["shaders", "cubemaps"];

	public async Task RegisterIfPresent(string pathToMod)
	{
		try
		{
			string file = Path.Combine(pathToMod, "bundles", "raidops", "fulton_kit_loot.bundle");
			if (!File.Exists(file))
			{
				logger.Info("TSC Fulton kit has no bundle of its own yet; it borrows the battery model in inventories.");
				return;
			}

			if (!templateTable.Items.TryGetValue(new MongoId(FultonKitOfferService.KitTemplateId), out TemplateItem? kit) ||
			    kit.Properties?.Prefab == null)
			{
				logger.Warning("TSC Fulton kit bundle found, but the kit item template is missing.");
				return;
			}

			if (bundleLoader.GetBundle(BundleKey) == null)
			{
				// Same relative layout SPT's own loader uses for bundles listed in bundles.json.
				string modPath = Path.GetRelativePath(Directory.GetCurrentDirectory(), pathToMod).Replace('\\', '/');
				string bundlePath = Path.Join(modPath, "bundles", BundleKey).Replace('\\', '/');
				BundleHashCacheEntry? hash = await bundleHashCache.GetOrCalculateHashAsync(bundlePath);
				if (hash == null)
				{
					logger.Error($"TSC Fulton kit bundle {BundleKey} is not a valid Unity asset bundle; keeping the borrowed model.");
					return;
				}

				bundleLoader.AddBundle(BundleKey, new BundleInfo
				{
					ModPath = modPath,
					Bundle = new BundleManifestEntry { Key = BundleKey, DependencyKeys = [.. DependencyKeys] },
					Crc = hash.Crc,
					Size = hash.Size,
					ModifiedUtcTicks = hash.ModifiedUtcTicks
				});
			}

			kit.Properties.Prefab.Path = BundleKey;
			kit.Properties.Prefab.Rcid = string.Empty;
			logger.Success("TSC Fulton kit uses its own bundle.");
		}
		catch (Exception ex)
		{
			logger.Warning($"TSC Fulton kit bundle could not be registered; keeping the borrowed model. {ex.Message}");
		}
	}
}
