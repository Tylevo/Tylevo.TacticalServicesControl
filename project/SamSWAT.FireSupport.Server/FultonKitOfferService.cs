using SamSWAT.FireSupport.ArysReloaded.Unity;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace SamSWAT.FireSupport.ArysReloaded;

/// <summary>
/// Keeps the Pilot's Fulton kit offer in step with the Fulton service settings: the kit
/// costs the configured Fulton price in the configured currency, and is not offered while
/// Fulton is disabled. The kit itself is the payment, so deploying it charges nothing.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class FultonKitOfferService(ISptLogger<FultonKitOfferService> logger, TradersTable tradersTable)
{
	public const string KitTemplateId = "66f51f3a0000000000000a10";
	public const string KitOfferId = "66f51f3a0000000000000a11";
	private const string ServiceKey = "Fulton";

	private readonly object _gate = new();
	private Item? _offer;
	private int _loyalLevel = 1;

	public void Initialize(FireSupportServerConfigService configService)
	{
		Apply(configService.GetConfigSnapshot());
		configService.RuntimeConfigChanged += Apply;
	}

	public void Apply(RaidOpsFireSupportServerConfig config)
	{
		lock (_gate)
		{
			Trader? pilot = tradersTable.GetTrader(new MongoId(TscPilotQuestlinePolicy.PilotId));
			if (pilot?.Assort?.Items == null)
			{
				return;
			}

			TraderAssort assort = pilot.Assort;
			MongoId offerId = new(KitOfferId);
			Item? listed = assort.Items.FirstOrDefault(item => item.Id == offerId);
			if (_offer == null && listed != null)
			{
				_offer = listed;
				_loyalLevel = assort.LoyalLevelItems.TryGetValue(offerId, out int level) ? level : 1;
			}

			if (_offer == null)
			{
				// Normal without the TSC Fulton add-on: its server files carry the kit and this offer.
				logger.Info("TSC Fulton add-on not installed: no Fulton kit at the Pilot.");
				return;
			}

			bool enabled = !config.Enabled.TryGetValue(ServiceKey, out bool on) || on;
			bool priced = config.Prices.TryGetValue(ServiceKey, out int price) && price > 0;
			bool currencyOk = ServicePaymentPolicy.TryResolveCurrency(config, ESupportType.Fulton, out PaymentCurrency currency);
			bool offered = enabled && priced && currencyOk;

			// Swap in new collections instead of editing the live ones, so a trader screen
			// being built on another thread never sees a half-changed assort.
			List<Item> items = assort.Items.Where(item => item.Id != offerId).ToList();
			var barter = new Dictionary<MongoId, List<List<BarterScheme>>>(assort.BarterScheme);
			var loyalty = new Dictionary<MongoId, int>(assort.LoyalLevelItems);
			barter.Remove(offerId);
			loyalty.Remove(offerId);
			if (offered)
			{
				items.Add(_offer);
				barter[offerId] =
				[
					[new BarterScheme { Count = price, Template = new MongoId(PaymentCurrencyInfo.GetTemplateId(currency)) }]
				];
				loyalty[offerId] = _loyalLevel;
			}

			pilot.Assort = assort with { Items = items, BarterScheme = barter, LoyalLevelItems = loyalty };
			logger.Info(offered
				? $"TSC Fulton kit offered by the Pilot for {price} {currency}."
				: "TSC Fulton kit not offered: Fulton is disabled or has no valid price.");
		}
	}
}
