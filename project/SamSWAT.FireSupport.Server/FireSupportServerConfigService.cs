using SamSWAT.FireSupport.ArysReloaded.Unity;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils.Cloners;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IOPath = System.IO.Path;

namespace SamSWAT.FireSupport.ArysReloaded;

[Injectable(InjectionType.Singleton)]
public sealed class FireSupportServerConfigService(
	ISptLogger<FireSupportServerConfigService> logger,
	ProfileHelper profileHelper,
	SaveServer saveServer,
	FireSupportAuthorizationLedger authorizationLedger,
	FireSupportProfileMutationGate profileMutationGate,
	TscPilotProgressionService pilotProgression,
	ICloner cloner)
{
	private const string ConfigFileName = "tsc-config.json";
	private const string LegacyConfigFileName = "raidops-firesupport.json";
	private const string AdminTokenFileName = "tsc-admin-token.txt";
	private const string LegacyAdminTokenFileName = "raidops-firesupport-admin-token.txt";
	private const string AdminTokenEnvironmentVariable = "TSC_ADMIN_TOKEN";
	private const string LegacyAdminTokenEnvironmentVariable = "RAIDOPS_FIRESUPPORT_ADMIN_TOKEN";
	private const float MinDoublePassSecondPassDelaySeconds = 6f;
	private const float MaxDoublePassSecondPassDelaySeconds = 45f;
	private static readonly TimeSpan s_purchaseRateLimitWindow = TimeSpan.FromSeconds(2);

	private static readonly JsonSerializerOptions s_jsonOptions = new()
	{
		PropertyNameCaseInsensitive = true,
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		WriteIndented = true
	};

	private readonly object _gate = new();
	private RaidOpsFireSupportServerConfig _config = CreateDefaultConfig();
	private readonly Dictionary<string, DateTimeOffset> _purchaseRateLimits = new(StringComparer.OrdinalIgnoreCase);
	private string _configPath = string.Empty;
	private string _adminTokenPath = string.Empty;
	private string _webRootPath = string.Empty;
	private string _storagePath = string.Empty;
	private DateTimeOffset _lastLoadedUtc;
	private DateTimeOffset _lastSavedUtc;
	private int? _lastDiskOnlySaveBaseRevision;
	private FireSupportPresetStore? _presetStore;

	/// <summary>Raised after a new configuration becomes the active one (apply, reload or reset).</summary>
	public event Action<RaidOpsFireSupportServerConfig>? RuntimeConfigChanged;

	/// <summary>
	/// The TSC Fulton add-on's server files (the kit item) are in this mod's folder. Without them the
	/// dashboard shows no Fulton fields.
	/// </summary>
	public static bool FultonAddonInstalled { get; private set; }

	public void Initialize(string pathToMod)
	{
		FultonAddonInstalled = File.Exists(IOPath.Combine(pathToMod, "db", "CustomItems", "FultonKit.json"));
		string configDirectory = IOPath.Combine(pathToMod, "config");
		Directory.CreateDirectory(configDirectory);
		_configPath = IOPath.Combine(configDirectory, ConfigFileName);
		MigrateLegacyConfigPath(configDirectory);
		_adminTokenPath = IOPath.Combine(configDirectory, AdminTokenFileName);
		MigrateLegacyAdminTokenPath(configDirectory);
		_webRootPath = IOPath.Combine(pathToMod, "web");
		_storagePath = IOPath.Combine(pathToMod, "storage");
		_presetStore = new FireSupportPresetStore(IOPath.Combine(configDirectory, "presets"), GetDashboardSchema(), CreateDefaultConfig());
		authorizationLedger.Initialize(_storagePath);
		EnsureAdminToken();

		lock (_gate)
		{
			RaidOpsFireSupportServerConfig candidate = LoadConfig();
			NormalizeConfig(candidate);
			if (!TryValidateConfig(candidate, out string validationError))
			{
				logger.Error(
					$"TSC config validation failed: {validationError} " +
					"Unsafe UH-60 service timing and cargo grid sizes are repaired automatically; an invalid " +
					"payment currency remains fail-closed until corrected in the dashboard.");
				RepairInvalidServiceSettings(candidate);
			}

			if (candidate.Revision <= 0)
			{
				candidate.Revision = 1;
			}

			SaveConfig(candidate);
			_config = candidate;
			_lastDiskOnlySaveBaseRevision = null;
		}

		logger.Success("TSC server config ready.");
		logger.Success("TSC Dashboard ready: /tsc/admin");
	}

	public string WebRootPath => _webRootPath;

	private void MigrateLegacyConfigPath(string configDirectory)
	{
		string legacyPath = IOPath.Combine(configDirectory, LegacyConfigFileName);
		if (File.Exists(_configPath) || !File.Exists(legacyPath))
		{
			return;
		}

		try
		{
			File.Copy(legacyPath, _configPath, overwrite: false);
			logger.Warning("TSC config migrated from legacy RaidOps config filename.");
		}
		catch (Exception ex)
		{
			logger.Warning($"TSC config migration skipped. {ex.Message}");
		}
	}

	private void MigrateLegacyAdminTokenPath(string configDirectory)
	{
		string legacyPath = IOPath.Combine(configDirectory, LegacyAdminTokenFileName);
		if (File.Exists(_adminTokenPath) || !File.Exists(legacyPath))
		{
			return;
		}

		try
		{
			File.Copy(legacyPath, _adminTokenPath, overwrite: false);
			logger.Warning("TSC admin token migrated from legacy filename.");
		}
		catch (Exception ex)
		{
			logger.Warning($"TSC admin token migration skipped. {ex.Message}");
		}
	}

	public object GetSnapshot(MongoId sessionId, FireSupportPurchaseRequest? request = null)
	{
		return GetSnapshotAsync(sessionId, request).GetAwaiter().GetResult();
	}

	public Task<object> GetSnapshotAsync(
		MongoId sessionId,
		FireSupportPurchaseRequest? request = null,
		bool includeStashCurrencyState = false,
		bool includePurchaseHistory = false)
	{
		// A GET must not publish cash that an in-flight purchase may still roll back.
		return profileMutationGate.RunAsync(() => Task.FromResult(CreateSnapshot(sessionId, request, includeStashCurrencyState, includePurchaseHistory)));
	}

	private object CreateSnapshot(MongoId sessionId, FireSupportPurchaseRequest? request, bool includeStashCurrencyState, bool includePurchaseHistory)
	{
		RaidOpsFireSupportServerConfig snapshot;
		lock (_gate)
		{
			snapshot = CloneConfig(_config);
		}

		snapshot.PlayerStateIncluded = false;
		snapshot.UplinkUnlocked = null;
		snapshot.ProgressionPermit = string.Empty;
		snapshot.StashCurrencyBalance = null;
		snapshot.StashCurrencyBalances = null;
		snapshot.StashRoubleBalance = null;
		snapshot.Authorizations = new Dictionary<string, int>();
		snapshot.PreparedPurchases = null;
		snapshot.PreparedPurchaseDetails = null;
		snapshot.StashCurrencyState = null;
		snapshot.PurchaseHistory = null;
		Dictionary<string, string>? preparedPurchases = null;
		Dictionary<string, FireSupportPreparedPurchaseQuote>?
			preparedPurchaseDetails = null;
		if (TryResolveAuthenticatedProfile(
			    sessionId,
			    request,
			    out PmcData? pmc,
			    out MongoId saveSessionId,
			    out _))
		{
			snapshot.PlayerStateIncluded = true;
			snapshot.UplinkUnlocked = pilotProgression.HasUnlockedUplink(pmc);
			snapshot.ProgressionPermit = pilotProgression.GetPermitForAuthenticatedProfile(pmc, saveSessionId);
			snapshot.StashCurrencyState = includeStashCurrencyState ? FireSupportStashCurrencySnapshot.Create(pmc) : null;
			if ((!includeStashCurrencyState || snapshot.StashCurrencyState != null) &&
			    FireSupportStashCurrencySnapshot.TryGetPaymentItems(pmc, out List<Item> paymentItems))
				snapshot.StashCurrencyBalances = Enum.GetValues<PaymentCurrency>().ToDictionary(
					currency => currency.ToString(), currency => (int)Math.Min(int.MaxValue, paymentItems
						.Where(item => string.Equals(item.Template.ToString(), PaymentCurrencyInfo.GetTemplateId(currency), StringComparison.OrdinalIgnoreCase))
						.Sum(item => (long)GetStackCount(item))));
			if (PaymentCurrencyInfo.TryParse(
				    snapshot.PaymentCurrency,
				    out PaymentCurrency paymentCurrency))
			{
				int? stashBalance = snapshot.StashCurrencyBalances?.GetValueOrDefault(paymentCurrency.ToString());
				snapshot.StashCurrencyBalance = stashBalance;
				// Keep the legacy alias only for RUB. Old clients then fail
				// closed instead of displaying a rouble balance while a new
				// server debits USD or EUR.
				snapshot.StashRoubleBalance =
					paymentCurrency == PaymentCurrency.RUB ? stashBalance : null;
			}
			string profileLedgerId = GetCanonicalProfileLedgerId(pmc, saveSessionId);
			if (includePurchaseHistory)
				snapshot.PurchaseHistory = authorizationLedger.GetPurchaseHistory(profileLedgerId);
			preparedPurchaseDetails =
				authorizationLedger.GetPreparedPersistentPurchaseDetails(profileLedgerId);
			preparedPurchases = preparedPurchaseDetails.ToDictionary(
				pair => pair.Key,
				pair => pair.Value.RequestId,
				StringComparer.OrdinalIgnoreCase);
			if (snapshot.PurchasePersistence?.Enabled == true)
			{
				snapshot.Authorizations = authorizationLedger.GetCredits(
					profileLedgerId,
					snapshot.PurchasePersistence.PendingUseTimeoutSeconds,
					snapshot.PurchasePersistence.MaxStoredAuthorizationsPerService);
			}
		}

		return preparedPurchases == null
			? snapshot
			: CreateAuthenticatedSnapshotPayload(
				snapshot,
				preparedPurchases,
				preparedPurchaseDetails ??
				new Dictionary<string, FireSupportPreparedPurchaseQuote>(
					StringComparer.OrdinalIgnoreCase));
	}

	private void PublishRuntimeConfig()
	{
		Action<RaidOpsFireSupportServerConfig>? listeners = RuntimeConfigChanged;
		if (listeners == null)
		{
			return;
		}

		try
		{
			listeners(GetConfigSnapshot());
		}
		catch (Exception ex)
		{
			logger.Warning($"TSC config listener failed: {ex.Message}");
		}
	}

	public RaidOpsFireSupportServerConfig GetConfigSnapshot()
	{
		lock (_gate)
		{
			return CloneConfig(_config);
		}
	}

	public async Task<FireSupportPurchaseResponse> TryPurchaseAsync(
		MongoId sessionId,
		FireSupportPurchaseRequest request)
	{
		return await profileMutationGate.RunAsync(
			() => TryPurchaseSerializedAsync(sessionId, request));
	}

	private async Task<FireSupportPurchaseResponse> TryPurchaseSerializedAsync(
		MongoId sessionId,
		FireSupportPurchaseRequest request)
	{
		const string persistentPurchaseAction = "BuyPersistentAuthorization";
		bool requiresPersistentPurchase = string.Equals(
			request.Action,
			persistentPurchaseAction,
			StringComparison.OrdinalIgnoreCase);
		string purchaseRequestId = requiresPersistentPurchase
			? request.RequestId?.Trim() ?? string.Empty
			: string.Empty;
		RaidOpsFireSupportServerConfig config;
		lock (_gate)
		{
			config = CloneConfig(_config);
		}
		bool supportTypeValid = TryResolveSupportType(request.SupportType, out ESupportType supportType);
		bool configuredCurrencyValid = ServicePaymentPolicy.TryResolveCurrency(config, supportType, out PaymentCurrency configuredCurrency);

		var response = new FireSupportPurchaseResponse
		{
			Ok = false,
			Reason = string.Empty,
			SupportType = request.SupportType,
			ServerRevision = config.Revision,
			PaymentSource = config.PaymentSource,
			Currency = configuredCurrencyValid
				? configuredCurrency.ToString()
				: ServicePaymentPolicy.GetCurrencyCode(config.PaymentCurrency, config.ServiceCurrencies, supportType),
			RequestId = purchaseRequestId.Length <= FireSupportAuthorizationLedger.MaxPersistentPurchaseRequestIdLength
				? purchaseRequestId
				: string.Empty
		};
		if (!supportTypeValid)
		{
			response.Reason = "InvalidSupportType";
			return response;
		}
		if (!configuredCurrencyValid)
		{
			// Never reinterpret an invalid current-schema currency as RUB. This
			// keeps hand-edited or corrupted config files fail-closed until the
			// administrator selects a supported currency explicitly.
			response.Reason = "InvalidPaymentCurrency";
			return response;
		}

		PmcData? pmc;
		MongoId saveSessionId;
		string profileDenialReason;
		lock (_gate)
		{
			if (!TryResolveProfileForPurchase(
				    sessionId,
				    request,
				    out pmc,
				    out saveSessionId,
				    out profileDenialReason))
			{
				response.Reason = profileDenialReason;
				return response;
			}
		}

		if (requiresPersistentPurchase &&
		    (string.IsNullOrWhiteSpace(purchaseRequestId) ||
		     purchaseRequestId.Length > FireSupportAuthorizationLedger.MaxPersistentPurchaseRequestIdLength))
		{
			response.Reason = "InvalidRequestId";
			return response;
		}

		response.RequestId = purchaseRequestId;

		if (!FireSupportStashCurrencySnapshot.TryGetPaymentItems(pmc, out _))
		{
			response.Reason = "ProfileInventoryUnavailable";
			return response;
		}

		response.SupportType = supportType.ToString();
		response.Cost = GetPrice(config, supportType);
		int requestedQuantity = request.Quantity <= 0 ? 1 : request.Quantity;
		if (requestedQuantity != 1)
		{
			response.Reason = "InvalidQuantity";
			return response;
		}

		response.PaymentSource = nameof(PaymentSource.StashRoubles);
		PaymentCurrency paymentCurrency = configuredCurrency;
		string currencyTemplateId = PaymentCurrencyInfo.GetTemplateId(paymentCurrency);

		int newBalance;
		int chargedFromStash = 0;
		string profileLedgerId = string.Empty;
		List<Item>? inventorySnapshot = null;
		DateTimeOffset purchaseTime = DateTimeOffset.UtcNow;
		bool preparedRecovery = false;
		string expectedPostDebitFingerprint = string.Empty;
		lock (_gate)
		{
			profileLedgerId = GetCanonicalProfileLedgerId(pmc, saveSessionId);
			if (requiresPersistentPurchase)
			{
				PersistentPurchaseReplayStatus replayStatus =
					authorizationLedger.GetPersistentPurchaseReplay(
						profileLedgerId,
						supportType,
						requestedQuantity,
						purchaseRequestId,
					out Dictionary<string, int> replayAuthorizations,
					out FireSupportPersistentPurchaseRecord? journalEntry);
				if (journalEntry != null)
				{
					// A prepared/accepted request keeps the original transaction
					// currency even if the administrator changes the live config.
					paymentCurrency = PaymentCurrencyInfo.Parse(journalEntry.Currency);
					currencyTemplateId = PaymentCurrencyInfo.GetTemplateId(paymentCurrency);
					response.Currency = paymentCurrency.ToString();
				}
				if (replayStatus == PersistentPurchaseReplayStatus.Accepted)
				{
					response.NewBalance = CountStashCurrency(pmc, currencyTemplateId);
					response.AuthorizationsIncluded = true;
					response.Authorizations = replayAuthorizations;
					response.Ok = true;
					response.Reason = "AlreadyAccepted";
					response.Cost = journalEntry?.Price ?? response.Cost;
					response.AuthorizationGranted = true;
					response.ChargedFromStash = 0;
					return response;
				}

				if (replayStatus == PersistentPurchaseReplayStatus.Conflict)
				{
					response.NewBalance = CountStashCurrency(pmc, currencyTemplateId);
					response.AuthorizationsIncluded = true;
					response.Authorizations = replayAuthorizations;
					response.Reason = "PurchaseRequestConflict";
					return response;
				}

				if (replayStatus == PersistentPurchaseReplayStatus.Prepared)
				{
					if (journalEntry == null)
					{
						response.Reason = "PersistentPurchasePending";
						response.NewBalance = CountStashCurrency(pmc, currencyTemplateId);
						return response;
					}

					response.Cost = journalEntry.Price;
					int recoveryBalance = CountStashCurrency(pmc, currencyTemplateId);
					string recoveryFingerprint =
						ComputeCurrencyInventoryFingerprint(pmc, currencyTemplateId);
					bool matchesPreDebitFingerprint = string.Equals(
						recoveryFingerprint,
						journalEntry.PreDebitFingerprint,
						StringComparison.OrdinalIgnoreCase);
					bool matchesExpectedPostDebitFingerprint = string.Equals(
						recoveryFingerprint,
						journalEntry.ExpectedPostDebitFingerprint,
						StringComparison.OrdinalIgnoreCase);
					bool finalizeWithoutDebit =
						journalEntry.Price == 0 && matchesExpectedPostDebitFingerprint;
					if (journalEntry.Price >= 0 &&
					    !finalizeWithoutDebit &&
					    matchesPreDebitFingerprint)
					{
						preparedRecovery = true;
						expectedPostDebitFingerprint = journalEntry.ExpectedPostDebitFingerprint;
						logger.Warning(
							$"TSC persistent purchase recovery resuming original-price debit sessionId={FormatLogId(saveSessionId)} supportType={supportType} requestId={FormatRequestId(purchaseRequestId)} balance={recoveryBalance}");
					}
					else if (finalizeWithoutDebit || matchesExpectedPostDebitFingerprint)
					{
						logger.Warning(
							$"TSC persistent purchase recovery detected the expected post-debit {paymentCurrency} inventory; finalizing without another charge sessionId={FormatLogId(saveSessionId)} supportType={supportType} requestId={FormatRequestId(purchaseRequestId)} balance={recoveryBalance}");

						bool recovered = authorizationLedger.TryFinalizePersistentPurchase(
							profileLedgerId,
							supportType,
							requestedQuantity,
							purchaseRequestId,
							out Dictionary<string, int> recoveredAuthorizations,
							out FireSupportPersistentPurchaseRecord? recoveredPurchase,
							out string recoveryReason);
						response.NewBalance = recoveryBalance;
						response.AuthorizationsIncluded = true;
						response.Authorizations = recoveredAuthorizations;
						response.Cost = recoveredPurchase?.Price ?? journalEntry.Price;
						if (!recovered)
						{
							logger.Error(
								$"TSC persistent purchase recovery finalize failed reason={recoveryReason} sessionId={FormatLogId(saveSessionId)} supportType={supportType} requestId={FormatRequestId(purchaseRequestId)}");
							response.Reason = "PersistentPurchasePending";
							return response;
						}

						MarkPurchaseAttempt(saveSessionId, supportType, DateTimeOffset.UtcNow);
						response.Ok = true;
						response.Reason = "AlreadyAccepted";
						response.AuthorizationGranted = true;
						response.ChargedFromStash = 0;
						return response;
					}
					else
					{
						logger.Warning(
							$"TSC persistent purchase recovery fingerprint mismatch; leaving purchase prepared sessionId={FormatLogId(saveSessionId)} supportType={supportType} requestId={FormatRequestId(purchaseRequestId)} preBalance={journalEntry.PreDebitBalance} expectedPostBalance={journalEntry.ExpectedPostDebitBalance} currentBalance={recoveryBalance}");
						response.Reason = "PersistentPurchasePending";
						response.NewBalance = recoveryBalance;
						response.AuthorizationsIncluded = true;
						response.Authorizations = replayAuthorizations;
						return response;
					}
				}
				else if (config.PurchasePersistence?.Enabled != true)
				{
					response.Reason = "PurchasePersistenceDisabled";
					response.NewBalance = CountStashCurrency(pmc, currencyTemplateId);
					return response;
				}
			}

			if (!preparedRecovery && !pilotProgression.HasUnlockedUplink(pmc))
			{
				response.Reason = TscPilotProgressionService.LockedReason;
				return response;
			}

			if (!preparedRecovery &&
			    !IsExpectedCurrencyAccepted(request.ExpectedCurrency, configuredCurrency))
			{
				response.Reason = "PurchaseCurrencyMismatch";
				response.NewBalance = CountStashCurrency(
					pmc,
					PaymentCurrencyInfo.GetTemplateId(configuredCurrency));
				logger.Warning(
					$"TSC purchase currency changed sessionId={FormatLogId(saveSessionId)} supportType={supportType} requestId={FormatRequestId(purchaseRequestId)} expectedCurrency={request.ExpectedCurrency ?? "<legacy>"} currentCurrency={configuredCurrency}");
				return response;
			}

			if (requiresPersistentPurchase &&
			    !preparedRecovery &&
			    request.ExpectedCost.HasValue &&
			    request.ExpectedCost.Value != response.Cost)
			{
				response.Reason = "PurchaseQuoteChanged";
				response.NewBalance = CountStashCurrency(pmc, currencyTemplateId);
				logger.Warning(
					$"TSC persistent purchase quote changed sessionId={FormatLogId(saveSessionId)} supportType={supportType} requestId={FormatRequestId(purchaseRequestId)} expectedCost={request.ExpectedCost.Value} currentCost={response.Cost}");
				return response;
			}

			if (!preparedRecovery && !IsServiceEnabled(config, supportType))
			{
				response.Reason = "ServiceUnavailable";
				return response;
			}

			// Persistent checkouts are serialized and journaled by request ID.
			// A second confirmed checkout may fill another available slot immediately;
			// replays cannot debit twice and ledger preparation enforces capacity.
			// Keep the time throttle for legacy purchases without that request journal.
			if (!requiresPersistentPurchase && !preparedRecovery &&
			    IsPurchaseRateLimited(saveSessionId, supportType, purchaseTime))
			{
				response.Reason = "RateLimited";
				response.NewBalance = CountStashCurrency(pmc, currencyTemplateId);
				logger.Warning($"TSC purchase denied reason=RateLimited sessionId={FormatLogId(saveSessionId)} supportType={supportType}");
				return response;
			}

			if (!requiresPersistentPurchase && config.PurchasePersistence?.Enabled == true)
			{
				Dictionary<string, int> credits = authorizationLedger.GetCredits(
					profileLedgerId,
					config.PurchasePersistence.PendingUseTimeoutSeconds,
					config.PurchasePersistence.MaxStoredAuthorizationsPerService);
				string supportKey = GetSupportKey(supportType);
				int currentCredits = credits.TryGetValue(supportKey, out int count) ? Math.Max(0, count) : 0;
				if (currentCredits + requestedQuantity > config.PurchasePersistence.MaxStoredAuthorizationsPerService)
				{
					response.Reason = "AuthorizationLimitReached";
					response.NewBalance = CountStashCurrency(pmc, currencyTemplateId);
					response.AuthorizationsIncluded = true;
					response.Authorizations = credits;
					return response;
				}
			}

			int stashBalance = CountStashCurrency(pmc, currencyTemplateId);
			if (stashBalance < response.Cost)
			{
				response.Reason = "InsufficientRoubles";
				response.NewBalance = stashBalance;
				return response;
			}

			if (pmc.Inventory?.Items == null)
			{
				response.Reason = "ProfileInventoryUnavailable";
				return response;
			}

			inventorySnapshot = cloner.Clone(pmc.Inventory.Items);
			if (inventorySnapshot == null)
			{
				response.Reason = "PaymentSnapshotFailed";
				return response;
			}

			if (requiresPersistentPurchase && !preparedRecovery)
			{
				string preDebitFingerprint =
					ComputeCurrencyInventoryFingerprint(pmc, currencyTemplateId);
				if (!TryComputeExpectedPostDebitFingerprint(
					    pmc,
					    currencyTemplateId,
					    response.Cost,
					    out string projectedPostDebitFingerprint,
					    out int projectedCharge) ||
				    projectedCharge != response.Cost)
				{
					logger.Error(
						$"TSC persistent purchase could not project the exact stash mutation sessionId={FormatLogId(saveSessionId)} supportType={supportType} requestId={FormatRequestId(purchaseRequestId)} expectedCharge={response.Cost} projectedCharge={projectedCharge}");
					response.Reason = "PaymentMutationFailed";
					response.NewBalance = stashBalance;
					return response;
				}

				expectedPostDebitFingerprint = projectedPostDebitFingerprint;
				bool prepared = authorizationLedger.TryPreparePersistentPurchase(
					profileLedgerId,
					supportType,
					requestedQuantity,
					response.Cost,
					response.Currency,
					stashBalance,
					preDebitFingerprint,
					expectedPostDebitFingerprint,
					config.PurchasePersistence!.MaxStoredAuthorizationsPerService,
					purchaseRequestId,
					out Dictionary<string, int> preparedAuthorizations,
					out FireSupportPersistentPurchaseRecord? preparedPurchase,
					out string prepareReason);
				response.AuthorizationsIncluded = true;
				response.Authorizations = preparedAuthorizations;
				if (!prepared)
				{
					logger.Warning(
						$"TSC persistent purchase prepare failed reason={prepareReason} sessionId={FormatLogId(saveSessionId)} supportType={supportType} requestId={FormatRequestId(purchaseRequestId)}");
					response.Reason = string.Equals(prepareReason, "AlreadyPrepared", StringComparison.OrdinalIgnoreCase)
						? "PersistentPurchasePending"
						: prepareReason;
					response.NewBalance = stashBalance;
					return response;
				}

				response.Cost = preparedPurchase?.Price ?? response.Cost;
				expectedPostDebitFingerprint =
					preparedPurchase?.ExpectedPostDebitFingerprint ?? expectedPostDebitFingerprint;
			}

			string actualPostDebitFingerprint = string.Empty;
			try
			{
				chargedFromStash = DebitStashCurrency(
					pmc,
					currencyTemplateId,
					response.Cost);
				newBalance = CountStashCurrency(pmc, currencyTemplateId);
				if (requiresPersistentPurchase)
				{
					actualPostDebitFingerprint =
						ComputeCurrencyInventoryFingerprint(pmc, currencyTemplateId);
				}
			}
			catch (Exception ex)
			{
				pmc.Inventory.Items = inventorySnapshot;
				logger.Error($"TSC stash payment mutation failed sessionId={FormatLogId(saveSessionId)}", ex);
				bool cancelled = !requiresPersistentPurchase ||
				                 TryCancelPreparedPersistentPurchase(
					                 profileLedgerId,
					                 supportType,
					                 requestedQuantity,
					                 purchaseRequestId,
					                 saveSessionId,
					                 "payment mutation failure");
				response.Reason = cancelled ? "PaymentMutationFailed" : "PersistentPurchasePending";
				response.NewBalance = CountStashCurrency(pmc, currencyTemplateId);
				return response;
			}

			if (chargedFromStash != response.Cost)
			{
				pmc.Inventory.Items = inventorySnapshot;
				bool cancelled = !requiresPersistentPurchase ||
				                 TryCancelPreparedPersistentPurchase(
					                 profileLedgerId,
					                 supportType,
					                 requestedQuantity,
					                 purchaseRequestId,
					                 saveSessionId,
					                 "incomplete payment mutation");
				response.Reason = cancelled ? "PaymentMutationFailed" : "PersistentPurchasePending";
				response.NewBalance = CountStashCurrency(pmc, currencyTemplateId);
				return response;
			}

			if (requiresPersistentPurchase &&
			    !string.Equals(
				    actualPostDebitFingerprint,
				    expectedPostDebitFingerprint,
				    StringComparison.OrdinalIgnoreCase))
			{
				pmc.Inventory.Items = inventorySnapshot;
				logger.Error(
					$"TSC persistent purchase post-debit {paymentCurrency} inventory fingerprint mismatch sessionId={FormatLogId(saveSessionId)} supportType={supportType} requestId={FormatRequestId(purchaseRequestId)}");
				bool cancelled = TryCancelPreparedPersistentPurchase(
					profileLedgerId,
					supportType,
					requestedQuantity,
					purchaseRequestId,
					saveSessionId,
					"post-debit inventory fingerprint mismatch");
				response.Reason = cancelled ? "PaymentMutationFailed" : "PersistentPurchasePending";
				response.NewBalance = CountStashCurrency(pmc, currencyTemplateId);
				return response;
			}
		}

		try
		{
			await saveServer.SaveProfileAsync(saveSessionId);
		}
		catch (Exception ex)
		{
			logger.Error($"TSC stash payment save failed sessionId={FormatLogId(saveSessionId)}", ex);
			bool rolledBack = await TryRollbackStashPaymentAsync(pmc, saveSessionId, inventorySnapshot, "profile save failure");
			bool cancelled = rolledBack &&
			                 (!requiresPersistentPurchase ||
			                  TryCancelPreparedPersistentPurchase(
				                  profileLedgerId,
				                  supportType,
				                  requestedQuantity,
				                  purchaseRequestId,
				                  saveSessionId,
				                  "profile save rollback"));
			response.Reason = requiresPersistentPurchase && !cancelled
				? "PersistentPurchasePending"
				: rolledBack ? "ProfileSaveFailed" : "PaymentRollbackFailed";
			response.NewBalance = CountStashCurrency(pmc, currencyTemplateId);
			response.ChargedFromStash = rolledBack ? 0 : chargedFromStash;
			return response;
		}

		if (requiresPersistentPurchase)
		{
			bool finalized = authorizationLedger.TryFinalizePersistentPurchase(
				profileLedgerId,
				supportType,
				requestedQuantity,
				purchaseRequestId,
				out Dictionary<string, int> authorizations,
				out FireSupportPersistentPurchaseRecord? finalizedPurchase,
				out string ledgerReason);
			response.AuthorizationsIncluded = true;
			response.Authorizations = authorizations;
			response.Cost = finalizedPurchase?.Price ?? response.Cost;
			if (!finalized)
			{
				logger.Warning(
					$"TSC persistent purchase finalize failed reason={ledgerReason} sessionId={FormatLogId(saveSessionId)} supportType={supportType} requestId={FormatRequestId(purchaseRequestId)}");
				bool rolledBack = await TryRollbackStashPaymentAsync(
					pmc,
					saveSessionId,
					inventorySnapshot,
					"persistent purchase finalize failure");
				bool cancelled = rolledBack &&
				                 TryCancelPreparedPersistentPurchase(
					                 profileLedgerId,
					                 supportType,
					                 requestedQuantity,
					                 purchaseRequestId,
					                 saveSessionId,
					                 "persistent purchase finalize rollback");
				response.Ok = false;
				response.Reason = rolledBack && cancelled ? ledgerReason : "PersistentPurchasePending";
				response.NewBalance = CountStashCurrency(pmc, currencyTemplateId);
				response.ChargedFromStash = rolledBack ? 0 : chargedFromStash;
				response.AuthorizationGranted = false;
				return response;
			}
		}
		else if (config.PurchasePersistence?.Enabled == true)
		{
			bool granted;
			Dictionary<string, int> authorizations;
			string ledgerReason;
			bool authorizationsIncluded;
			try
			{
				granted = authorizationLedger.TryGrant(
					profileLedgerId,
					supportType,
					requestedQuantity,
					response.Cost,
					response.Currency,
					config.PurchasePersistence.MaxStoredAuthorizationsPerService,
					config.PurchasePersistence.PendingUseTimeoutSeconds,
					out authorizations,
					out ledgerReason);
				authorizationsIncluded = !string.Equals(
					ledgerReason,
					"InvalidAuthorizationRequest",
					StringComparison.OrdinalIgnoreCase);
			}
			catch (Exception ex)
			{
				logger.Error($"TSC authorization ledger grant threw sessionId={FormatLogId(saveSessionId)} supportType={supportType}", ex);
				granted = false;
				authorizations = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
				ledgerReason = "AuthorizationLedgerSaveFailed";
				authorizationsIncluded = false;
			}

			if (!granted)
			{
				logger.Warning(
					$"TSC authorization ledger grant failed reason={ledgerReason} sessionId={FormatLogId(saveSessionId)} supportType={supportType}");
				bool rolledBack = await TryRollbackStashPaymentAsync(pmc, saveSessionId, inventorySnapshot, "authorization grant failure");
				response.Ok = false;
				response.Reason = rolledBack ? ledgerReason : "PaymentRollbackFailed";
				response.NewBalance = CountStashCurrency(pmc, currencyTemplateId);
				response.ChargedFromStash = rolledBack ? 0 : chargedFromStash;
				response.AuthorizationGranted = false;
				if (authorizationsIncluded)
				{
					response.AuthorizationsIncluded = true;
					response.Authorizations = authorizations;
				}
				return response;
			}

			response.AuthorizationsIncluded = true;
			response.Authorizations = authorizations;
		}

		lock (_gate)
		{
			MarkPurchaseAttempt(saveSessionId, supportType, DateTimeOffset.UtcNow);
		}

		response.Ok = true;
		response.Reason = "Accepted";
		response.NewBalance = newBalance;
		response.ChargedFromStash = chargedFromStash;
		response.AuthorizationGranted = true;

		logger.Success(
			$"TSC authorization purchased: {supportType}. sessionId={FormatLogId(saveSessionId)} cost={response.Cost} currency={response.Currency} chargedFromStash={chargedFromStash} newBalance={newBalance} revision={config.Revision}");
		return response;
	}

	private async Task<bool> TryRollbackStashPaymentAsync(
		PmcData pmc,
		MongoId saveSessionId,
		List<Item>? inventorySnapshot,
		string reason)
	{
		if (inventorySnapshot == null || pmc.Inventory == null)
		{
			logger.Error($"TSC stash payment rollback unavailable sessionId={FormatLogId(saveSessionId)} reason={reason}");
			return false;
		}

		try
		{
			pmc.Inventory.Items = inventorySnapshot;
			await saveServer.SaveProfileAsync(saveSessionId);
			logger.Warning($"TSC stash payment rolled back sessionId={FormatLogId(saveSessionId)} reason={reason}");
			return true;
		}
		catch (Exception ex)
		{
			logger.Error($"TSC stash payment rollback save failed sessionId={FormatLogId(saveSessionId)} reason={reason}", ex);
			return false;
		}
	}

	private bool TryCancelPreparedPersistentPurchase(
		string profileLedgerId,
		ESupportType supportType,
		int quantity,
		string requestId,
		MongoId saveSessionId,
		string context)
	{
		try
		{
			bool cancelled = authorizationLedger.TryCancelPreparedPersistentPurchase(
				profileLedgerId,
				supportType,
				quantity,
				requestId,
				out string cancellationReason);
			if (!cancelled)
			{
				logger.Error(
					$"TSC persistent purchase cancellation failed reason={cancellationReason} context={context} sessionId={FormatLogId(saveSessionId)} supportType={supportType} requestId={FormatRequestId(requestId)}");
			}

			return cancelled;
		}
		catch (Exception ex)
		{
			logger.Error(
				$"TSC persistent purchase cancellation threw context={context} sessionId={FormatLogId(saveSessionId)} supportType={supportType} requestId={FormatRequestId(requestId)}",
				ex);
			return false;
		}
	}

	public FireSupportPurchaseResponse TryConsumeAuthorization(
		MongoId sessionId,
		FireSupportPurchaseRequest request)
	{
		return TryMutateAuthorization(sessionId, request, AuthorizationMutation.Consume);
	}

	public FireSupportPurchaseResponse TryRefundAuthorization(
		MongoId sessionId,
		FireSupportPurchaseRequest request)
	{
		return TryMutateAuthorization(sessionId, request, AuthorizationMutation.Refund);
	}

	public FireSupportPurchaseResponse TryCommitAuthorization(
		MongoId sessionId,
		FireSupportPurchaseRequest request)
	{
		return TryMutateAuthorization(sessionId, request, AuthorizationMutation.Commit);
	}

	private FireSupportPurchaseResponse TryMutateAuthorization(
		MongoId sessionId,
		FireSupportPurchaseRequest request,
		AuthorizationMutation mutation)
	{
		RaidOpsFireSupportServerConfig config;
		lock (_gate)
		{
			config = CloneConfig(_config);
		}

		var response = new FireSupportPurchaseResponse
		{
			Ok = false,
			Reason = string.Empty,
			SupportType = request.SupportType,
			ServerRevision = config.Revision,
			PaymentSource = config.PaymentSource,
			Currency = string.Empty,
			RequestId = request.RequestId
		};

		if (config.PurchasePersistence?.Enabled != true)
		{
			response.Reason = "PurchasePersistenceDisabled";
			return response;
		}

		if (!TryResolveSupportType(request.SupportType, out ESupportType supportType))
		{
			response.Reason = "InvalidSupportType";
			return response;
		}

		response.SupportType = supportType.ToString();
		if (!TryResolveProfileForPurchase(sessionId, request, out PmcData? pmc, out MongoId saveSessionId, out string profileDenialReason))
		{
			response.Reason = profileDenialReason;
			return response;
		}
		response.Currency = ServicePaymentPolicy.GetCurrencyCode(config.PaymentCurrency, config.ServiceCurrencies, supportType);

		string profileLedgerId = GetCanonicalProfileLedgerId(pmc, saveSessionId);
		bool ok;
		Dictionary<string, int> authorizations;
		string reason;
		if (mutation == AuthorizationMutation.Consume)
		{
			if (!pilotProgression.HasUnlockedUplink(pmc))
			{
				response.Reason = TscPilotProgressionService.LockedReason;
				return response;
			}

			ok = authorizationLedger.TryConsume(
				profileLedgerId,
				supportType,
				request.RequestId,
				config.PurchasePersistence.MaxStoredAuthorizationsPerService,
				config.PurchasePersistence.PendingUseTimeoutSeconds,
				out authorizations,
				out reason);
		}
		else if (mutation == AuthorizationMutation.Commit)
		{
			ok = authorizationLedger.TryCommit(
				profileLedgerId,
				supportType,
				request.RequestId,
				config.PurchasePersistence.MaxStoredAuthorizationsPerService,
				config.PurchasePersistence.PendingUseTimeoutSeconds,
				out authorizations,
				out reason);
		}
		else
		{
			ok = authorizationLedger.TryRefund(
				profileLedgerId,
				supportType,
				request.RequestId,
				config.PurchasePersistence.MaxStoredAuthorizationsPerService,
				config.PurchasePersistence.PendingUseTimeoutSeconds,
				string.IsNullOrWhiteSpace(request.Action) ? "DispatchFailed" : request.Action,
				out authorizations,
				out reason);
		}

		response.Ok = ok;
		response.Reason = ok && string.IsNullOrWhiteSpace(reason)
			? mutation.ToString()
			: reason;
		response.AuthorizationConsumed = mutation != AuthorizationMutation.Refund && ok;
		response.AuthorizationGranted = mutation == AuthorizationMutation.Refund && ok;
		response.AuthorizationsIncluded = !string.Equals(
			reason,
			"InvalidAuthorizationRequest",
			StringComparison.OrdinalIgnoreCase);
		response.Authorizations = authorizations;
		logger.Success(
			$"TSC authorization {mutation.ToString().ToLowerInvariant()} result={response.Reason} sessionId={FormatLogId(saveSessionId)} supportType={supportType}");
		return response;
	}

	private enum AuthorizationMutation
	{
		Consume,
		Commit,
		Refund
	}

	public bool IsAdminRequestAuthorized(string? authorizationHeader, string? tokenHeader)
	{
		return IsAdminRequestAuthorized(authorizationHeader, tokenHeader, isLocalRequest: false);
	}

	public bool IsAdminRequestAuthorized(string? authorizationHeader, string? tokenHeader, bool isLocalRequest)
	{
		if (!IsAdminDashboardAccessible(isLocalRequest, out _))
		{
			return false;
		}

		if (isLocalRequest && !GetAdminDashboardSettings().RequireTokenForLocalhost)
		{
			return true;
		}

		string expectedToken = GetAdminToken();
		if (string.IsNullOrWhiteSpace(expectedToken))
		{
			return false;
		}

		return IsTokenMatch(expectedToken, ExtractBearerToken(authorizationHeader)) ||
		       IsTokenMatch(expectedToken, tokenHeader);
	}

	public bool IsAdminDashboardAccessible(bool isLocalRequest, out string denialReason)
	{
		RaidOpsFireSupportServerConfig.AdminDashboardSettings settings = GetAdminDashboardSettings();
		if (!settings.Enabled)
		{
			denialReason = "TSC Dashboard is disabled.";
			return false;
		}

		if (!isLocalRequest && !settings.AllowRemoteAccess)
		{
			denialReason = "TSC Dashboard remote access is disabled.";
			return false;
		}

		denialReason = string.Empty;
		return true;
	}

	public object GetHealth(bool includeDiagnostics, bool isLocalRequest = false)
	{
		RaidOpsFireSupportServerConfig snapshot;
		lock (_gate)
		{
			snapshot = CloneConfig(_config);
		}

		object adminDashboard = GetAdminDashboardStatus(snapshot, isLocalRequest);

		if (!includeDiagnostics)
		{
			return new
			{
				ok = true,
				revision = snapshot.Revision,
				paymentMode = snapshot.PaymentMode,
				paymentSource = snapshot.PaymentSource,
				paymentCurrency = snapshot.PaymentCurrency,
				requestCooldownSeconds = snapshot.RequestCooldownSeconds,
				adminDashboard,
				adminTokenConfigured = !string.IsNullOrWhiteSpace(GetAdminToken()),
				lastLoadedUtc = _lastLoadedUtc,
				lastSavedUtc = _lastSavedUtc
			};
		}

		return new
		{
			ok = true,
			revision = snapshot.Revision,
			paymentMode = snapshot.PaymentMode,
			paymentSource = snapshot.PaymentSource,
			paymentCurrency = snapshot.PaymentCurrency,
			requestCooldownSeconds = snapshot.RequestCooldownSeconds,
			configFile = ConfigFileName,
			adminTokenFile = AdminTokenFileName,
			webRoot = "web",
			configPath = _configPath,
			webRootPath = _webRootPath,
			adminDashboard,
			adminTokenConfigured = !string.IsNullOrWhiteSpace(GetAdminToken()),
			lastLoadedUtc = _lastLoadedUtc,
			lastSavedUtc = _lastSavedUtc
		};
	}

	public FireSupportPresetCollection GetPresets() => FireSupportPresetCatalog.Create(CreateDefaultConfig());

	public FireSupportSavedPresetCollection GetSavedPresets() => _presetStore?.Read() ??
		new() { Warning = "The preset library is not initialized." };

	public bool TrySavePreset(JsonElement payload, out FireSupportPreset? preset, out string error, out bool storageFailure)
	{
		if (_presetStore != null) return _presetStore.TrySave(payload, out preset, out error, out storageFailure);
		preset = null;
		error = "The preset library is not initialized.";
		storageFailure = true;
		return false;
	}

	public bool TryRemovePreset(JsonElement payload, out string error, out bool storageFailure)
	{
		if (_presetStore != null) return _presetStore.TryRemove(payload, out error, out storageFailure);
		error = "The preset library is not initialized.";
		storageFailure = true;
		return false;
	}

	/// <summary>Field definitions shared by the dashboard and preset validation.</summary>
	public object GetDashboardSchema() => BuildDashboardSchema(hideFultonFields: !FultonAddonInstalled);

	public static bool IsFultonSetting(string path) => path.EndsWith(".Fulton", StringComparison.Ordinal);

	[ThreadStatic] private static bool s_hideFultonFields;

	private object BuildDashboardSchema(bool hideFultonFields)
	{
		s_hideFultonFields = hideFultonFields;
		try
		{
			return BuildDashboardSchemaCore();
		}
		finally
		{
			s_hideFultonFields = false;
		}
	}

	private object BuildDashboardSchemaCore()
	{
		return new
		{
			sections = new object[]
			{
				Section("main", "Main",
					Field("paymentMode", "Payment Mode", "select", options: new[] { "PhoneAuthorizations" }),
					Field("requestCooldownSeconds", "Request Cooldown", "number", min: 0, max: 1800, step: 15),
					Field("revision", "Config Revision", "readonly")),
				Section("admin", "Admin Dashboard",
					Field("adminDashboard.enabled", "Dashboard Enabled", "toggle"),
					Field("adminDashboard.allowRemoteAccess", "Allow Remote Access", "toggle"),
					Field("adminDashboard.requireTokenForLocalhost", "Require Token Locally", "toggle")),
				Section("persistence", "Purchase Persistence",
					Field("purchasePersistence.enabled", "Persistent Authorizations", "toggle"),
					Field("purchasePersistence.maxStoredAuthorizationsPerService", "Max Stored Per Service", "number", min: 1, max: 25, step: 1),
					Field("purchasePersistence.pendingUseTimeoutSeconds", "Pending Use Timeout", "number", min: GetRequiredPendingUseTimeoutSeconds(), max: 1800, step: 5),
					Field("purchasePersistence.spendCreditsBeforeCash", "Spend Credits First", "toggle"),
					Field("purchasePersistence.allowAutoPurchaseOnUse", "Allow Auto Purchase On Use", "toggle")),
				Section("payment", "Payment",
					Field("paymentCurrency", "Payment Currency", "select", options: new[] { "RUB", "USD", "EUR", "GP", "BTC" })),
				Section("pricing", "Service Pricing",
					Field("serviceCurrencies.A10", "A-10 Currency", "select", options: new[] { "Inherit", "RUB", "USD", "EUR", "GP", "BTC" }),
					Field("prices.A10", "A-10 Price", "number", min: 0, max: 10000000, step: 1, slider: true),
					Field("serviceCurrencies.DoublePass", "Double Pass Currency", "select", options: new[] { "Inherit", "RUB", "USD", "EUR", "GP", "BTC" }),
					Field("prices.DoublePass", "Double Pass Price", "number", min: 0, max: 10000000, step: 1, slider: true),
					Field("serviceCurrencies.Mortar", "Mortar Currency", "select", options: new[] { "Inherit", "RUB", "USD", "EUR", "GP", "BTC" }),
					Field("prices.Mortar", "Mortar Price", "number", min: 0, max: 10000000, step: 1, slider: true),
					Field("serviceCurrencies.Escort", "Covered Extraction Currency", "select", options: new[] { "Inherit", "RUB", "USD", "EUR", "GP", "BTC" }),
					Field("prices.Escort", "Covered Extraction Price", "number", min: 0, max: 10000000, step: 1, slider: true),
					Field("serviceCurrencies.Uav", "UAV Currency", "select", options: new[] { "Inherit", "RUB", "USD", "EUR", "GP", "BTC" }),
					Field("prices.Uav", "UAV Price", "number", min: 0, max: 10000000, step: 1, slider: true),
					Field("serviceCurrencies.FocusedSweep", "Focused Sweep Currency", "select", options: new[] { "Inherit", "RUB", "USD", "EUR", "GP", "BTC" }),
					Field("prices.FocusedSweep", "Focused Sweep Price", "number", min: 0, max: 10000000, step: 1, slider: true),
					Field("serviceCurrencies.Extraction", "Extraction Currency", "select", options: new[] { "Inherit", "RUB", "USD", "EUR", "GP", "BTC" }),
					Field("prices.Extraction", "Extraction Price", "number", min: 0, max: 10000000, step: 1, slider: true),
					Field("serviceCurrencies.PriorityExfil", "Cargo Transfer Currency", "select", options: new[] { "Inherit", "RUB", "USD", "EUR", "GP", "BTC" }),
					Field("prices.PriorityExfil", "Cargo Transfer Price", "number", min: 0, max: 10000000, step: 1, slider: true),
					Field("serviceCurrencies.Fulton", "Fulton Skyhook Currency", "select", options: new[] { "Inherit", "RUB", "USD", "EUR", "GP", "BTC" }),
					Field("prices.Fulton", "Fulton Skyhook Price", "number", min: 0, max: 10000000, step: 1, slider: true)),
				Section("services", "Service Toggles",
					Field("enabled.A10", "A-10 Enabled", "toggle"),
					Field("enabled.DoublePass", "Double Pass Enabled", "toggle"),
					Field("enabled.Mortar", "Mortar Enabled (needs the Mortar Strikes mod)", "toggle"),
					Field("enabled.Escort", "Covered Extraction Enabled (needs the HH-60 add-on)", "toggle"),
					Field("enabled.Uav", "UAV Enabled", "toggle"),
					Field("enabled.FocusedSweep", "Focused Sweep Enabled", "toggle"),
					Field("enabled.Extraction", "Extraction Enabled", "toggle"),
					Field("enabled.PriorityExfil", "Cargo Transfer Enabled", "toggle"),
					Field("enabled.Fulton", "Fulton Skyhook Enabled (single-player)", "toggle")),
				Section("recon", "Recon Services",
					Field("uav.durationSeconds", "UAV Duration", "number", min: 5, max: 1800, step: 5, slider: true),
					Field("uav.rangeMeters", "UAV Range", "number", min: 25, max: 1000, step: 25, slider: true),
					Field("uav.scanIntervalSeconds", "UAV Scan Interval", "number", min: 0.1, max: 10, step: 0.1),
					Field("focusedSweep.durationSeconds", "Focused Sweep Duration", "number", min: 5, max: 1800, step: 5, slider: true),
					Field("focusedSweep.rangeMeters", "Focused Sweep Range", "number", min: 25, max: 1000, step: 25, slider: true),
					Field("focusedSweep.scanIntervalSeconds", "Focused Sweep Scan Interval", "number", min: 0.1, max: 10, step: 0.05)),
				Section("extraction", "UH-60 Services",
					Field("priorityExfil.gridWidth", "Cargo Grid Columns", "number", min: 0, max: CargoGridPolicy.MaxWidth, step: 1),
					Field("priorityExfil.gridHeight", "Cargo Grid Rows", "number", min: 0, max: CargoGridPolicy.MaxHeight, step: 1),
					Field("extraction.dispatchDelaySeconds", "Extraction Dispatch Delay", "number", min: 0, max: ExtractionTimingPolicy.MaxDispatchDelaySeconds, step: 1),
					Field("extraction.waitTimeSeconds", "Extraction Wait Time", "number", min: ExtractionTimingPolicy.MinWaitTimeSeconds, max: ExtractionTimingPolicy.MaxWaitTimeSeconds, step: 5, slider: true),
					Field("extraction.extractTimeSeconds", "Extraction Time", "number", min: ExtractionTimingPolicy.MinExtractTimeSeconds, max: ExtractionTimingPolicy.MaxExtractTimeSeconds, step: 1),
					Field("extraction.speedMultiplier", "Extraction Speed Multiplier", "number", min: ExtractionTimingPolicy.MinSpeedMultiplier, max: ExtractionTimingPolicy.MaxSpeedMultiplier, step: 0.05, slider: true),
					Field("priorityExfil.dispatchDelaySeconds", "Cargo Dispatch Delay", "number", min: 0, max: ExtractionTimingPolicy.MaxDispatchDelaySeconds, step: 1),
					Field("priorityExfil.waitTimeSeconds", "Cargo Wait Time", "number", min: ExtractionTimingPolicy.MinWaitTimeSeconds, max: ExtractionTimingPolicy.MaxWaitTimeSeconds, step: 5, slider: true),
					Field("priorityExfil.speedMultiplier", "Cargo Speed Multiplier", "number", min: ExtractionTimingPolicy.MinSpeedMultiplier, max: ExtractionTimingPolicy.MaxSpeedMultiplier, step: 0.05, slider: true)),
				Section("fire", "Fire Support",
					Field("doublePass.secondPassDelaySeconds", "Double Pass Delay", "number", min: MinDoublePassSecondPassDelaySeconds, max: MaxDoublePassSecondPassDelaySeconds, step: 1))
			}
		};
	}

	public bool TryUpdateConfig(
		RaidOpsFireSupportServerConfig incoming,
		out string error,
		int? expectedRevision = null)
	{
		return TryUpdateConfig(incoming, out error, out _, expectedRevision);
	}

	public bool TryUpdateConfig(
		RaidOpsFireSupportServerConfig incoming,
		out string error,
		out bool revisionConflict,
		int? expectedRevision = null)
	{
		return TryEditConfig(incoming, out error, out revisionConflict,
			expectedRevision, applyToRuntime: true, saveToDisk: true);
	}

	public bool TryApplyConfig(
		RaidOpsFireSupportServerConfig incoming,
		out string error,
		int expectedRevision)
	{
		return TryEditConfig(incoming, out error, out _,
			expectedRevision, applyToRuntime: true, saveToDisk: false);
	}

	public bool TrySaveConfig(
		RaidOpsFireSupportServerConfig incoming,
		out string error,
		int expectedRevision)
	{
		return TryEditConfig(incoming, out error, out _,
			expectedRevision, applyToRuntime: false, saveToDisk: true);
	}

	private bool TryEditConfig(
		RaidOpsFireSupportServerConfig incoming,
		out string error,
		out bool revisionConflict,
		int? expectedRevision,
		bool applyToRuntime,
		bool saveToDisk)
	{
		error = string.Empty;
		revisionConflict = false;
		try
		{
			RaidOpsFireSupportServerConfig candidate = CloneConfig(incoming);
			NormalizeConfig(candidate);
			if (!TryValidateConfig(candidate, out error))
			{
				return false;
			}

			lock (_gate)
			{
				bool runtimeMatches = !applyToRuntime || ConfigsEquivalentExceptRevision(candidate, _config);
				bool diskMatches = !saveToDisk || DiskConfigMatches(candidate);
				if (runtimeMatches && diskMatches)
				{
					incoming.Revision = _config.Revision;
					return true;
				}

				// SIC retains the original editor JSON after Save. Permit Apply
				// of that exact saved draft only while this is still the latest
				// edit; any intervening change invalidates the bridge.
				bool appliesLatestSavedDraft = applyToRuntime && !saveToDisk &&
					expectedRevision.HasValue && expectedRevision == _lastDiskOnlySaveBaseRevision &&
					expectedRevision.Value == _config.Revision - 1 && DiskConfigMatches(candidate);
				if (expectedRevision.HasValue && expectedRevision.Value != _config.Revision && !appliesLatestSavedDraft)
				{
					revisionConflict = true;
					error =
						$"Config revision changed from {expectedRevision.Value} to {_config.Revision}. " +
						"Reload the editor before saving.";
					return false;
				}

				int previousRevision = _config.Revision;
				candidate.Revision = checked(previousRevision + 1);
				if (saveToDisk)
				{
					// Publish the file before changing any runtime state. A failed
					// write leaves the active values and edit generation untouched.
					SaveConfig(candidate);
				}

				if (applyToRuntime)
				{
					_config = candidate;
				}
				else
				{
					// Revision is also the shared editor generation. Disk-only edits
					// must invalidate stale dashboard and SIC sessions.
					_config.Revision = candidate.Revision;
				}

				incoming.Revision = candidate.Revision;
				_lastDiskOnlySaveBaseRevision = !applyToRuntime && saveToDisk ? previousRevision : null;
			}

			logger.Success($"TSC config updated revision={incoming.Revision}");
			if (applyToRuntime)
			{
				PublishRuntimeConfig();
			}

			return true;
		}
		catch (Exception ex)
		{
			logger.Error("TSC config update failed.", ex);
			error = ex.Message;
			return false;
		}
	}

	private bool DiskConfigMatches(RaidOpsFireSupportServerConfig candidate)
	{
		try
		{
			RaidOpsFireSupportServerConfig saved = ReadConfigFile();
			return ConfigsEquivalentExceptRevision(candidate, saved);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
		{
			// An explicit save may replace a missing or malformed file. It must
			// still pass the revision check and succeed at atomic publication.
			return false;
		}
	}

	public bool TryGetDiskConfigSnapshot(out RaidOpsFireSupportServerConfig snapshot, out string error)
	{
		snapshot = CreateDefaultConfig();
		error = string.Empty;
		try
		{
			lock (_gate)
			{
				RaidOpsFireSupportServerConfig candidate = ReadConfigFile();
				NormalizeConfig(candidate);
				if (!TryValidateConfig(candidate, out error))
				{
					return false;
				}

				candidate.Revision = _config.Revision;
				snapshot = candidate;
				return true;
			}
		}
		catch (Exception ex)
		{
			error = ex.Message;
			return false;
		}
	}

	public bool TryReloadConfig(out RaidOpsFireSupportServerConfig snapshot, out string error)
	{
		error = string.Empty;
		snapshot = CreateDefaultConfig();
		try
		{
			lock (_gate)
			{
				if (!TryGetDiskConfigSnapshot(out RaidOpsFireSupportServerConfig candidate, out error) ||
				    !TryUpdateConfig(candidate, out error, _config.Revision))
				{
					return false;
				}

				_lastLoadedUtc = DateTimeOffset.UtcNow;
				snapshot = CloneConfig(_config);
			}

			logger.Success($"TSC config reloaded revision={snapshot.Revision}");
			return true;
		}
		catch (Exception ex)
		{
			logger.Error("TSC config reload failed.", ex);
			error = ex.Message;
			return false;
		}
	}

	public bool TryResetConfig(out RaidOpsFireSupportServerConfig snapshot, out string error)
	{
		error = string.Empty;
		snapshot = CreateDefaultConfig();
		try
		{
			lock (_gate)
			{
				RaidOpsFireSupportServerConfig candidate = CreateDefaultConfig();
				candidate.Revision = checked(_config.Revision + 1);
				SaveConfig(candidate);
				_config = candidate;
				_lastDiskOnlySaveBaseRevision = null;
				snapshot = CloneConfig(_config);
			}

			logger.Success($"TSC config reset revision={snapshot.Revision}");
			PublishRuntimeConfig();
			return true;
		}
		catch (Exception ex)
		{
			logger.Error("TSC config reset failed.", ex);
			error = ex.Message;
			return false;
		}
	}

	private RaidOpsFireSupportServerConfig LoadConfig()
	{
		if (!File.Exists(_configPath))
		{
			return CreateDefaultConfig();
		}

		try
		{
			RaidOpsFireSupportServerConfig loaded = ReadConfigFile();
			_lastLoadedUtc = DateTimeOffset.UtcNow;
			return loaded;
		}
		catch (Exception ex)
		{
			logger.Warning($"TSC config failed to load; using defaults. {ex.Message}");
			return CreateDefaultConfig();
		}
	}

	private RaidOpsFireSupportServerConfig ReadConfigFile()
	{
		return JsonSerializer.Deserialize<RaidOpsFireSupportServerConfig>(
			File.ReadAllText(_configPath), s_jsonOptions) ??
			throw new InvalidDataException("TSC config must contain a JSON object.");
	}

	private void SaveConfig(RaidOpsFireSupportServerConfig config)
	{
		if (string.IsNullOrWhiteSpace(_configPath))
		{
			throw new InvalidOperationException("TSC config storage has not been initialized.");
		}

		string temporaryPath = _configPath + $".{Guid.NewGuid():N}.tmp";
		try
		{
			using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
			{
				JsonSerializer.Serialize(stream, config, s_jsonOptions);
				stream.Flush(flushToDisk: true);
			}

			if (File.Exists(_configPath))
			{
				ReplaceConfigFile(() => File.Replace(temporaryPath, _configPath, destinationBackupFileName: null));
			}
			else
			{
				File.Move(temporaryPath, _configPath);
			}

			_lastSavedUtc = DateTimeOffset.UtcNow;
		}
		finally
		{
			try
			{
				File.Delete(temporaryPath);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				logger.Warning($"TSC could not remove temporary config file: {exception.Message}");
			}
		}
	}

	internal static void ReplaceConfigFile(Action replace, Action<int>? wait = null)
	{
		// Windows can briefly hold a just-written config open. Retry only errors
		// that leave both original filenames intact; never fall back to truncating
		// the live file or retry an ambiguous partial replacement (1176/1177).
		for (int attempt = 0; ; attempt++)
		{
			try
			{
				replace();
				return;
			}
			catch (IOException exception) when (attempt < 3 &&
				(exception.HResult & 0xffff) is 32 or 33 or 1175)
			{
				(wait ?? Thread.Sleep)(50 * (attempt + 1));
			}
		}
	}

	private void EnsureAdminToken()
	{
		if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(AdminTokenEnvironmentVariable)) ||
		    !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(LegacyAdminTokenEnvironmentVariable)) ||
		    File.Exists(_adminTokenPath))
		{
			return;
		}

		byte[] bytes = RandomNumberGenerator.GetBytes(32);
		string token = Convert.ToHexString(bytes);
		File.WriteAllText(_adminTokenPath, token);
		logger.Warning("TSC admin token created in the mod config directory.");
	}

	private string GetAdminToken()
	{
		string? token = Environment.GetEnvironmentVariable(AdminTokenEnvironmentVariable);
		if (!string.IsNullOrWhiteSpace(token))
		{
			return token.Trim();
		}

		token = Environment.GetEnvironmentVariable(LegacyAdminTokenEnvironmentVariable);
		if (!string.IsNullOrWhiteSpace(token))
		{
			return token.Trim();
		}

		if (File.Exists(_adminTokenPath))
		{
			return File.ReadAllText(_adminTokenPath).Trim();
		}

		return string.Empty;
	}

	private static object Section(string id, string label, params object?[] fields)
	{
		// A null field is one that does not apply here (a Fulton field without the Fulton add-on).
		object[] shown = fields.Where(field => field != null).Select(field => field!).ToArray();
		return new { id, label, fields = shown };
	}

	private static object? Field(
		string path,
		string label,
		string type,
		double? min = null,
		double? max = null,
		double? step = null,
		bool slider = false,
		string[]? options = null)
	{
		if (s_hideFultonFields && IsFultonSetting(path))
		{
			return null;
		}

		return new
		{
			path,
			label,
			type,
			min,
			max,
			step,
			slider,
			options = options ?? Array.Empty<string>()
		};
	}

	private bool TryResolveAuthenticatedProfile(
		MongoId httpSessionId,
		FireSupportPurchaseRequest? request,
		[NotNullWhen(true)] out PmcData? pmc,
		out MongoId saveSessionId,
		out bool identityMismatch)
	{
		pmc = null;
		saveSessionId = default;
		identityMismatch = false;

		if (!IsUsableMongoId(httpSessionId) ||
		    !TryGetPmcProfileBySession(httpSessionId, out PmcData? sessionProfile))
		{
			return false;
		}

		saveSessionId = ResolveSaveSessionId(sessionProfile, httpSessionId);
		if (!IsUsableMongoId(saveSessionId))
		{
			return false;
		}

		if (request != null && !RequestHintsMatchProfile(sessionProfile, request, saveSessionId))
		{
			identityMismatch = true;
			return false;
		}

		pmc = sessionProfile;
		return true;
	}

	private static bool ConfigsEquivalentExceptRevision(
		RaidOpsFireSupportServerConfig first,
		RaidOpsFireSupportServerConfig second)
	{
		RaidOpsFireSupportServerConfig firstCopy = CloneConfig(first);
		RaidOpsFireSupportServerConfig secondCopy = CloneConfig(second);
		firstCopy.Revision = 0;
		secondCopy.Revision = 0;
		return string.Equals(
			JsonSerializer.Serialize(firstCopy, s_jsonOptions),
			JsonSerializer.Serialize(secondCopy, s_jsonOptions),
			StringComparison.Ordinal);
	}

	private bool TryResolveProfileForPurchase(
		MongoId httpSessionId,
		FireSupportPurchaseRequest request,
		[NotNullWhen(true)] out PmcData? pmc,
		out MongoId saveSessionId,
		out string denialReason)
	{
		pmc = null;
		saveSessionId = default;
		denialReason = "ProfileNotFound";

		if (!TryResolveAuthenticatedProfile(
			    httpSessionId,
			    request,
			    out PmcData? sessionProfile,
			    out MongoId resolvedSaveSessionId,
			    out bool identityMismatch))
		{
			if (identityMismatch)
			{
				denialReason = "ProfileSessionMismatch";
				logger.Warning($"TSC purchase denied reason=ProfileSessionMismatch sessionId={FormatLogId(httpSessionId)}");
			}

			return false;
		}

		pmc = sessionProfile;
		saveSessionId = resolvedSaveSessionId;
		return true;
	}

	private bool RequestHintsMatchProfile(
		PmcData resolvedProfile,
		FireSupportPurchaseRequest request,
		MongoId resolvedSessionId)
	{
		if (!string.IsNullOrWhiteSpace(request.ProfileId))
		{
			if (!TryCreateMongoId(request.ProfileId, out MongoId profileId) ||
			    !TryGetPmcProfileByProfileId(profileId, out PmcData? profileHint) ||
			    !IsSameProfile(resolvedProfile, profileHint))
			{
				return false;
			}
		}

		if (!string.IsNullOrWhiteSpace(request.SessionId))
		{
			if (!TryCreateMongoId(request.SessionId, out MongoId sessionId))
			{
				return false;
			}

			if (!AreSameMongoId(sessionId, resolvedSessionId))
			{
				bool matchesSessionProfile =
					TryGetPmcProfileBySession(sessionId, out PmcData? sessionHint) &&
					IsSameProfile(resolvedProfile, sessionHint);
				bool matchesPmcProfile =
					TryGetPmcProfileByProfileId(sessionId, out PmcData? profileHint) &&
					IsSameProfile(resolvedProfile, profileHint);
				if (!matchesSessionProfile && !matchesPmcProfile)
				{
					return false;
				}
			}
		}

		return true;
	}

	private bool TryGetPmcProfileBySession(
		MongoId sessionId,
		[NotNullWhen(true)] out PmcData? pmc)
	{
		pmc = null;
		if (!IsUsableMongoId(sessionId))
		{
			return false;
		}

		try
		{
			pmc = profileHelper.GetPmcProfile(sessionId);
			return pmc != null;
		}
		catch
		{
			return false;
		}
	}

	private bool TryGetPmcProfileByProfileId(
		MongoId profileId,
		[NotNullWhen(true)] out PmcData? pmc)
	{
		pmc = null;
		if (!IsUsableMongoId(profileId))
		{
			return false;
		}

		try
		{
			pmc = profileHelper.GetProfileByPmcId(profileId);
			return pmc != null;
		}
		catch
		{
			return false;
		}
	}

	private bool IsPurchaseRateLimited(MongoId saveSessionId, ESupportType supportType, DateTimeOffset now)
	{
		PrunePurchaseRateLimits(now);
		return _purchaseRateLimits.TryGetValue(GetPurchaseRateLimitKey(saveSessionId, supportType), out DateTimeOffset lastAttempt) &&
		       now - lastAttempt < s_purchaseRateLimitWindow;
	}

	private void MarkPurchaseAttempt(MongoId saveSessionId, ESupportType supportType, DateTimeOffset now)
	{
		_purchaseRateLimits[GetPurchaseRateLimitKey(saveSessionId, supportType)] = now;
	}

	private void PrunePurchaseRateLimits(DateTimeOffset now)
	{
		foreach (string key in _purchaseRateLimits
			         .Where(pair => now - pair.Value > TimeSpan.FromMinutes(5))
			         .Select(pair => pair.Key)
			         .ToList())
		{
			_purchaseRateLimits.Remove(key);
		}
	}

	private static string GetPurchaseRateLimitKey(MongoId saveSessionId, ESupportType supportType)
	{
		return $"{saveSessionId}:{supportType}";
	}

	private static MongoId ResolveSaveSessionId(PmcData pmc, MongoId fallback)
	{
		if (pmc.SessionId.HasValue && IsUsableMongoId(pmc.SessionId.Value))
		{
			return pmc.SessionId.Value;
		}

		return fallback;
	}

	private static bool TryCreateMongoId(string? value, out MongoId mongoId)
	{
		mongoId = default;
		if (string.IsNullOrWhiteSpace(value))
		{
			return false;
		}

		try
		{
			mongoId = new MongoId(value.Trim());
			return IsUsableMongoId(mongoId);
		}
		catch
		{
			return false;
		}
	}

	private static bool IsUsableMongoId(MongoId mongoId)
	{
		return !mongoId.IsEmpty && !string.IsNullOrWhiteSpace(mongoId.ToString());
	}

	private static bool IsSameProfile(PmcData left, PmcData right)
	{
		if (ReferenceEquals(left, right))
		{
			return true;
		}

		if (left.Id.HasValue &&
		    right.Id.HasValue &&
		    AreSameMongoId(left.Id.Value, right.Id.Value))
		{
			return true;
		}

		return left.SessionId.HasValue &&
		       right.SessionId.HasValue &&
		       AreSameMongoId(left.SessionId.Value, right.SessionId.Value);
	}

	private static bool AreSameMongoId(MongoId left, MongoId right)
	{
		return IsUsableMongoId(left) &&
		       IsUsableMongoId(right) &&
		       string.Equals(left.ToString(), right.ToString(), StringComparison.OrdinalIgnoreCase);
	}

	private static int CountStashCurrency(PmcData pmc, string currencyTemplateId)
	{
		return (int)Math.Min(int.MaxValue, GetStashCurrencyStacks(pmc, currencyTemplateId).Sum(item => (long)GetStackCount(item)));
	}

	private static string ComputeCurrencyInventoryFingerprint(
		PmcData pmc,
		string currencyTemplateId)
	{
		return ComputeCurrencyInventoryFingerprint(
			GetStashCurrencyStacks(pmc, currencyTemplateId)
				.Select(stack =>
					new KeyValuePair<string, int>(
						stack.Id.ToString().ToLowerInvariant(),
						GetStackCount(stack))));
	}

	private static bool TryComputeExpectedPostDebitFingerprint(
		PmcData pmc,
		string currencyTemplateId,
		int amount,
		out string fingerprint,
		out int projectedCharge)
	{
		fingerprint = string.Empty;
		projectedCharge = 0;
		if (amount < 0)
		{
			return false;
		}

		List<Item> stacks =
			GetStashCurrencyStacks(pmc, currencyTemplateId).ToList();
		var projectedCounts = stacks.ToDictionary(
			stack => stack.Id.ToString(),
			GetStackCount,
			StringComparer.OrdinalIgnoreCase);
		var removedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		int remaining = amount;

		foreach (Item stack in stacks)
		{
			if (remaining <= 0)
			{
				break;
			}

			string stackId = stack.Id.ToString();
			int stackCount = projectedCounts[stackId];
			int take = Math.Min(stackCount, remaining);
			remaining -= take;

			if (take >= stackCount)
			{
				removedIds.Add(stackId);
				continue;
			}

			projectedCounts[stackId] = stackCount - take;
		}

		projectedCharge = amount - remaining;
		fingerprint = ComputeCurrencyInventoryFingerprint(
			stacks
				.Where(stack => !removedIds.Contains(stack.Id.ToString()))
				.Select(stack =>
					new KeyValuePair<string, int>(
						stack.Id.ToString().ToLowerInvariant(),
						projectedCounts[stack.Id.ToString()])));
		return remaining == 0;
	}

	private static string ComputeCurrencyInventoryFingerprint(
		IEnumerable<KeyValuePair<string, int>> stacks)
	{
		var fingerprintInput = new StringBuilder();
		foreach (KeyValuePair<string, int> stack in stacks
			         .OrderBy(entry => entry.Key, StringComparer.Ordinal))
		{
			fingerprintInput
				.Append(stack.Key)
				.Append(':')
				.Append(stack.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))
				.Append('\n');
		}

		byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(fingerprintInput.ToString()));
		return Convert.ToHexString(hash);
	}

	private static int DebitStashCurrency(
		PmcData pmc,
		string currencyTemplateId,
		int amount)
	{
		int remaining = amount;
		foreach (Item stack in GetStashCurrencyStacks(pmc, currencyTemplateId).ToList())
		{
			if (remaining <= 0)
			{
				break;
			}

			int stackCount = GetStackCount(stack);
			int take = Math.Min(stackCount, remaining);
			remaining -= take;

			if (take >= stackCount)
			{
				pmc.Inventory!.Items!.Remove(stack);
				continue;
			}

			stack.Upd ??= new Upd();
			stack.Upd.StackObjectsCount = stackCount - take;
		}

		return amount - remaining;
	}

	private static IEnumerable<Item> GetStashCurrencyStacks(PmcData pmc, string currencyTemplateId)
	{
		if (!FireSupportStashCurrencySnapshot.TryGetPaymentItems(pmc, out List<Item> paymentItems))
			throw new InvalidOperationException("The stash payment inventory is invalid.");
		return paymentItems.Where(item => string.Equals(item.Template.ToString(), currencyTemplateId, StringComparison.OrdinalIgnoreCase));
	}

	private static int GetStackCount(Item item) => (int)(item.Upd?.StackObjectsCount ?? 1d);

	private static bool TryResolveSupportType(string value, out ESupportType supportType)
	{
		if (Enum.TryParse(value, ignoreCase: true, out supportType) && ServicePaymentPolicy.GetServiceKey(supportType).Length != 0)
		{
			return true;
		}

		supportType = value?.Trim().ToLowerInvariant() switch
		{
			"a10" => ESupportType.Strafe,
			"strafe" => ESupportType.Strafe,
			"doublepass" => ESupportType.DoubleStrafe,
			"doublestrafe" => ESupportType.DoubleStrafe,
			"extraction" => ESupportType.Extract,
			"extract" => ESupportType.Extract,
			"priorityexfil" => ESupportType.PriorityExfil,
			"uav" => ESupportType.Uav,
			"focusedsweep" => ESupportType.FocusedSweep,
			"mortar" => ESupportType.Mortar,
			"escort" => ESupportType.Escort,
			"helicopterescort" => ESupportType.Escort,
			"fulton" => ESupportType.Fulton,
			_ => ESupportType.None
		};

		return supportType != ESupportType.None;
	}

	private static int GetPrice(RaidOpsFireSupportServerConfig config, ESupportType supportType)
	{
		string key = GetConfigKey(supportType);
		return config.Prices.TryGetValue(key, out int price)
			? Math.Max(0, price)
			: 0;
	}

	private static bool IsServiceEnabled(RaidOpsFireSupportServerConfig config, ESupportType supportType)
	{
		string key = GetConfigKey(supportType);
		return !config.Enabled.TryGetValue(key, out bool enabled) || enabled;
	}

	private static string GetConfigKey(ESupportType supportType)
	{
		return ServicePaymentPolicy.GetServiceKey(supportType);
	}

	private static void NormalizeConfig(RaidOpsFireSupportServerConfig config)
	{
		RaidOpsFireSupportServerConfig defaults = CreateDefaultConfig();
		int sourceSchemaVersion =
			FireSupportServerConfigMigration.NormalizePersistedFields(
				config,
				defaults);
		// The retired YY radial modes (DirectRadial, Hybrid) and unknown values
		// become the default, PhoneAuthorizations.
		config.PaymentMode = Enum.TryParse(config.PaymentMode, ignoreCase: true, out PaymentMode paymentMode) &&
		                     Enum.IsDefined(typeof(PaymentMode), paymentMode)
			? paymentMode.ToString()
			: defaults.PaymentMode;
		config.PaymentSource = nameof(PaymentSource.StashRoubles);
		if (PaymentCurrencyInfo.TryParse(
			    config.PaymentCurrency,
			    out PaymentCurrency paymentCurrency))
		{
			config.PaymentCurrency = paymentCurrency.ToString();
		}
		else if (sourceSchemaVersion < 3)
		{
			// Pre-currency configs were RUB-only. Migrate that one known legacy
			// case, but preserve invalid schema-3 input so validation rejects it.
			config.PaymentCurrency = nameof(PaymentCurrency.RUB);
		}
		else
		{
			config.PaymentCurrency = config.PaymentCurrency?.Trim() ?? string.Empty;
		}
		config.RequestCooldownSeconds = config.RequestCooldownSeconds < 0
			? defaults.RequestCooldownSeconds
			: config.RequestCooldownSeconds;
		config.Prices = MergeDictionary(config.Prices, defaults.Prices);
		foreach (string service in config.ServiceCurrencies.Keys.ToArray())
		{
			string selected = config.ServiceCurrencies[service]?.Trim() ?? string.Empty;
			config.ServiceCurrencies[service] = string.Equals(selected, "Inherit", StringComparison.OrdinalIgnoreCase)
				? "Inherit" : PaymentCurrencyInfo.TryParse(selected, out PaymentCurrency currency) ? currency.ToString() : selected;
		}
		config.Enabled = MergeDictionary(config.Enabled, defaults.Enabled);
		config.AdminDashboard = NormalizeAdminDashboardSettings(config.AdminDashboard, defaults.AdminDashboard);
		config.PurchasePersistence = NormalizePurchasePersistenceSettings(config.PurchasePersistence, defaults.PurchasePersistence);
		config.Uav = NormalizeUavSettings(config.Uav, defaults.Uav);
		config.FocusedSweep = NormalizeUavSettings(config.FocusedSweep, defaults.FocusedSweep);
		config.Extraction = NormalizeExtractionSettings(config.Extraction, defaults.Extraction);
		config.PriorityExfil = NormalizeCargoSettings(config.PriorityExfil, defaults.PriorityExfil);
		config.A10 = config.A10 ?? defaults.A10;
		config.DoublePass = NormalizeA10Settings(config.DoublePass, defaults.DoublePass);
	}

	private static Dictionary<TKey, TValue> MergeDictionary<TKey, TValue>(
		Dictionary<TKey, TValue>? values,
		Dictionary<TKey, TValue> defaults)
		where TKey : notnull
	{
		var merged = new Dictionary<TKey, TValue>(defaults);
		if (values == null)
		{
			return merged;
		}

		foreach ((TKey key, TValue value) in values)
		{
			merged[key] = value;
		}

		return merged;
	}

	private static RaidOpsFireSupportServerConfig.UavSettings NormalizeUavSettings(
		RaidOpsFireSupportServerConfig.UavSettings? settings,
		RaidOpsFireSupportServerConfig.UavSettings defaults)
	{
		settings ??= new RaidOpsFireSupportServerConfig.UavSettings();
		settings.DurationSeconds = settings.DurationSeconds <= 0 ? defaults.DurationSeconds : settings.DurationSeconds;
		settings.RangeMeters = settings.RangeMeters <= 0f ? defaults.RangeMeters : settings.RangeMeters;
		settings.ScanIntervalSeconds = settings.ScanIntervalSeconds <= 0f
			? defaults.ScanIntervalSeconds
			: settings.ScanIntervalSeconds;
		return settings;
	}

	private static RaidOpsFireSupportServerConfig.AdminDashboardSettings NormalizeAdminDashboardSettings(
		RaidOpsFireSupportServerConfig.AdminDashboardSettings? settings,
		RaidOpsFireSupportServerConfig.AdminDashboardSettings defaults)
	{
		return settings ?? defaults;
	}

	private static RaidOpsFireSupportServerConfig.PurchasePersistenceSettings NormalizePurchasePersistenceSettings(
		RaidOpsFireSupportServerConfig.PurchasePersistenceSettings? settings,
		RaidOpsFireSupportServerConfig.PurchasePersistenceSettings defaults)
	{
		settings ??= defaults;
		settings.Mode = string.Equals(settings.Mode, "PersistentAuthorizations", StringComparison.OrdinalIgnoreCase)
			? "PersistentAuthorizations"
			: defaults.Mode;
		settings.ConsumeOn = string.Equals(settings.ConsumeOn, "AuthorizationAccepted", StringComparison.OrdinalIgnoreCase)
			? "AuthorizationAccepted"
			: defaults.ConsumeOn;
		settings.MaxStoredAuthorizationsPerService = settings.MaxStoredAuthorizationsPerService <= 0
			? defaults.MaxStoredAuthorizationsPerService
			: settings.MaxStoredAuthorizationsPerService;
		settings.PendingUseTimeoutSeconds = settings.PendingUseTimeoutSeconds <= 0
			? defaults.PendingUseTimeoutSeconds
			: settings.PendingUseTimeoutSeconds;
		return settings;
	}

	private static RaidOpsFireSupportServerConfig.ExtractionSettings NormalizeExtractionSettings(
		RaidOpsFireSupportServerConfig.ExtractionSettings? settings,
		RaidOpsFireSupportServerConfig.ExtractionSettings defaults)
	{
		return settings ?? defaults;
	}

	private static RaidOpsFireSupportServerConfig.CargoSettings NormalizeCargoSettings(
		RaidOpsFireSupportServerConfig.CargoSettings? settings,
		RaidOpsFireSupportServerConfig.CargoSettings defaults)
	{
		return settings ?? defaults;
	}

	private static bool TryValidateConfig(
		RaidOpsFireSupportServerConfig config,
		out string error)
	{
		if (!PaymentCurrencyInfo.TryParse(
			    config.PaymentCurrency,
			    out _))
		{
			error =
				$"paymentCurrency ({config.PaymentCurrency ?? "<missing>"}) must be RUB, USD, EUR, GP, or BTC.";
			return false;
		}

		string[] serviceKeys = { "A10", "DoublePass", "Uav", "FocusedSweep", "Extraction", "PriorityExfil", "Mortar", "Escort", "Fulton" };
		var seenServiceKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach ((string service, string selected) in config.ServiceCurrencies)
		{
			if (!serviceKeys.Contains(service, StringComparer.OrdinalIgnoreCase) || !seenServiceKeys.Add(service) ||
			    (!string.Equals(selected, "Inherit", StringComparison.Ordinal) && !PaymentCurrencyInfo.TryParse(selected, out _)))
			{
				error = $"serviceCurrencies.{service} must select Inherit, RUB, USD, EUR, GP, or BTC for one known service.";
				return false;
			}
		}

		if (!TryValidateExtractionTiming(config.Extraction, "extraction", out error))
		{
			return false;
		}

		if (!TryValidateCargoTiming(
			    config.PriorityExfil,
			    "priorityExfil",
			    out error))
		{
			return false;
		}

		if (!CargoGridPolicy.TryValidate(
			    config.PriorityExfil.GridWidth,
			    config.PriorityExfil.GridHeight,
			    "priorityExfil",
			    out error))
		{
			return false;
		}

		int requiredPendingTimeout = GetRequiredPendingUseTimeoutSeconds();
		if (config.PurchasePersistence?.Enabled == true &&
		    config.PurchasePersistence.PendingUseTimeoutSeconds <
		    requiredPendingTimeout)
		{
			error =
				$"purchasePersistence.pendingUseTimeoutSeconds " +
				$"({config.PurchasePersistence.PendingUseTimeoutSeconds}) must be >= " +
				$"{requiredPendingTimeout} seconds for the supported extraction dispatch " +
				$"maximum ({ExtractionTimingPolicy.MaxDispatchDelaySeconds:0.##}) plus authority settlement margin.";
			return false;
		}

		error = string.Empty;
		return true;
	}

	private static bool TryValidateExtractionTiming(
		RaidOpsFireSupportServerConfig.ExtractionSettings settings,
		string path,
		out string error)
	{
		return ExtractionTimingPolicy.TryValidate(
			ToExtractionTimingValues(settings),
			path,
			out error);
	}

	private static bool TryValidateCargoTiming(
		RaidOpsFireSupportServerConfig.CargoSettings settings,
		string path,
		out string error)
	{
		return CargoTimingPolicy.TryValidate(
			ToCargoTimingValues(settings),
			path,
			out error);
	}

	private static void RepairInvalidServiceSettings(
		RaidOpsFireSupportServerConfig config)
	{
		RaidOpsFireSupportServerConfig defaults = CreateDefaultConfig();
		RepairExtractionTiming(config.Extraction, defaults.Extraction);
		RepairCargoTiming(config.PriorityExfil, defaults.PriorityExfil);
		if (!CargoGridPolicy.IsValidWidth(config.PriorityExfil.GridWidth))
		{
			config.PriorityExfil.GridWidth = defaults.PriorityExfil.GridWidth;
		}
		if (!CargoGridPolicy.IsValidHeight(config.PriorityExfil.GridHeight))
		{
			config.PriorityExfil.GridHeight = defaults.PriorityExfil.GridHeight;
		}
		int requiredPendingTimeout = GetRequiredPendingUseTimeoutSeconds();
		if (config.PurchasePersistence?.Enabled == true &&
		    config.PurchasePersistence.PendingUseTimeoutSeconds <
		    requiredPendingTimeout)
		{
			config.PurchasePersistence.PendingUseTimeoutSeconds =
				requiredPendingTimeout;
		}
	}

	private static int GetRequiredPendingUseTimeoutSeconds()
	{
		// Local BepInEx timing remains a supported fallback when shared server
		// tuning is unavailable or disabled. Size the ledger reservation for the
		// full supported dispatch range, not only the current dashboard values.
		return ExtractionTimingPolicy.GetRequiredPendingUseTimeoutSeconds();
	}

	private static void RepairExtractionTiming(
		RaidOpsFireSupportServerConfig.ExtractionSettings settings,
		RaidOpsFireSupportServerConfig.ExtractionSettings defaults)
	{
		ExtractionTimingValues repaired = ExtractionTimingPolicy.Repair(
			ToExtractionTimingValues(settings),
			ToExtractionTimingValues(defaults));
		settings.DispatchDelaySeconds = repaired.DispatchDelaySeconds;
		settings.WaitTimeSeconds = repaired.WaitTimeSeconds;
		settings.ExtractTimeSeconds = repaired.ExtractTimeSeconds;
		settings.SpeedMultiplier = repaired.SpeedMultiplier;
	}

	private static void RepairCargoTiming(
		RaidOpsFireSupportServerConfig.CargoSettings settings,
		RaidOpsFireSupportServerConfig.CargoSettings defaults)
	{
		ExtractionTimingValues repaired = CargoTimingPolicy.Repair(
			ToCargoTimingValues(settings),
			ToCargoTimingValues(defaults));
		settings.DispatchDelaySeconds = repaired.DispatchDelaySeconds;
		settings.WaitTimeSeconds = repaired.WaitTimeSeconds;
		settings.SpeedMultiplier = repaired.SpeedMultiplier;
	}

	private static ExtractionTimingValues ToExtractionTimingValues(
		RaidOpsFireSupportServerConfig.ExtractionSettings settings)
	{
		return new ExtractionTimingValues(
			settings.DispatchDelaySeconds,
			settings.WaitTimeSeconds,
			settings.ExtractTimeSeconds,
			settings.SpeedMultiplier);
	}

	private static ExtractionTimingValues ToCargoTimingValues(
		RaidOpsFireSupportServerConfig.CargoSettings settings)
	{
		return new ExtractionTimingValues(
			settings.DispatchDelaySeconds,
			settings.WaitTimeSeconds,
			settings.ExtractTimeSeconds,
			settings.SpeedMultiplier);
	}

	private static RaidOpsFireSupportServerConfig.A10Settings NormalizeA10Settings(
		RaidOpsFireSupportServerConfig.A10Settings? settings,
		RaidOpsFireSupportServerConfig.A10Settings defaults)
	{
		settings ??= defaults;
		settings.SecondPassDelaySeconds =
			float.IsNaN(settings.SecondPassDelaySeconds) ||
			float.IsInfinity(settings.SecondPassDelaySeconds) ||
			settings.SecondPassDelaySeconds <= 0f
				? defaults.SecondPassDelaySeconds
				: Math.Clamp(
					settings.SecondPassDelaySeconds,
					MinDoublePassSecondPassDelaySeconds,
					MaxDoublePassSecondPassDelaySeconds);
		return settings;
	}
	private static RaidOpsFireSupportServerConfig CloneConfig(RaidOpsFireSupportServerConfig config)
	{
		return JsonSerializer.Deserialize<RaidOpsFireSupportServerConfig>(
			       JsonSerializer.Serialize(config, s_jsonOptions),
			       s_jsonOptions) ??
		       CreateDefaultConfig();
	}

	private static Dictionary<string, JsonElement> CreateAuthenticatedSnapshotPayload(
		RaidOpsFireSupportServerConfig snapshot,
		Dictionary<string, string> preparedPurchases,
		Dictionary<string, FireSupportPreparedPurchaseQuote>
			preparedPurchaseDetails)
	{
		Dictionary<string, JsonElement> payload =
			JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
				JsonSerializer.Serialize(snapshot, s_jsonOptions),
				s_jsonOptions) ??
			new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
		payload["preparedPurchases"] =
			JsonSerializer.SerializeToElement(preparedPurchases, s_jsonOptions);
		payload["preparedPurchaseDetails"] =
			JsonSerializer.SerializeToElement(
				preparedPurchaseDetails,
				s_jsonOptions);
		return payload;
	}

	private static TEnum ParseEnum<TEnum>(string value, TEnum fallback)
		where TEnum : struct
	{
		return Enum.TryParse(value, ignoreCase: true, out TEnum parsed)
			? parsed
			: fallback;
	}

	private static bool IsExpectedCurrencyAccepted(
		string? expectedCurrency,
		PaymentCurrency configuredCurrency)
	{
		// Currency was added after the original RUB-only protocol. Legacy
		// requests remain valid only while the server is still configured for
		// RUB; USD/EUR require an explicit quote identity from a new client.
		if (string.IsNullOrWhiteSpace(expectedCurrency))
		{
			return configuredCurrency == PaymentCurrency.RUB;
		}

		return Enum.TryParse(
			       expectedCurrency.Trim(),
			       ignoreCase: true,
			       out PaymentCurrency parsed) &&
		       Enum.IsDefined(typeof(PaymentCurrency), parsed) &&
		       parsed == configuredCurrency;
	}

	private static string? ExtractBearerToken(string? authorizationHeader)
	{
		if (string.IsNullOrWhiteSpace(authorizationHeader))
		{
			return null;
		}

		const string bearerPrefix = "Bearer ";
		return authorizationHeader.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase)
			? authorizationHeader[bearerPrefix.Length..].Trim()
			: authorizationHeader.Trim();
	}

	private static bool IsTokenMatch(string expectedToken, string? providedToken)
	{
		if (string.IsNullOrWhiteSpace(providedToken))
		{
			return false;
		}

		byte[] expectedBytes = Encoding.UTF8.GetBytes(expectedToken);
		byte[] providedBytes = Encoding.UTF8.GetBytes(providedToken.Trim());
		return expectedBytes.Length == providedBytes.Length &&
		       CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
	}

	private static string FormatLogId(MongoId mongoId)
	{
		if (!IsUsableMongoId(mongoId))
		{
			return "<empty>";
		}

		string value = mongoId.ToString();
		int keep = Math.Min(6, value.Length);
		return $"...{value[^keep..]}";
	}

	private static string FormatRequestId(string? requestId)
	{
		if (string.IsNullOrWhiteSpace(requestId))
		{
			return "<empty>";
		}

		string value = requestId.Trim();
		int keep = Math.Min(8, value.Length);
		return $"...{value[^keep..]}";
	}

	private static string GetCanonicalProfileLedgerId(PmcData pmc, MongoId saveSessionId)
	{
		// v1.0.8 clients keyed the ledger with the PMC profile ID. Resolving that
		// ID from the authenticated profile preserves those credits without
		// trusting a request hint. The authenticated save session is only a
		// fallback for malformed legacy profiles that have no usable PMC ID.
		if (pmc.Id.HasValue && IsUsableMongoId(pmc.Id.Value))
		{
			return pmc.Id.Value.ToString();
		}

		return saveSessionId.ToString();
	}

	private RaidOpsFireSupportServerConfig.AdminDashboardSettings GetAdminDashboardSettings()
	{
		lock (_gate)
		{
			return CloneConfig(_config).AdminDashboard ?? CreateDefaultConfig().AdminDashboard;
		}
	}

	private object GetAdminDashboardStatus(RaidOpsFireSupportServerConfig snapshot, bool isLocalRequest)
	{
		RaidOpsFireSupportServerConfig.AdminDashboardSettings settings =
			snapshot.AdminDashboard ?? CreateDefaultConfig().AdminDashboard;
		return new
		{
			settings.Enabled,
			settings.AllowRemoteAccess,
			settings.RequireTokenForLocalhost,
			isLocalRequest,
			tokenRequired = !isLocalRequest || settings.RequireTokenForLocalhost,
			accessible = settings.Enabled && (isLocalRequest || settings.AllowRemoteAccess)
		};
	}

	private static string GetSupportKey(ESupportType supportType)
	{
		return supportType switch
		{
			ESupportType.Strafe => "A10",
			ESupportType.DoubleStrafe => "DoublePass",
			ESupportType.Extract => "Extraction",
			ESupportType.PriorityExfil => "PriorityExfil",
			ESupportType.Uav => "Uav",
			ESupportType.FocusedSweep => "FocusedSweep",
			ESupportType.Mortar => "Mortar",
			ESupportType.Escort => "Escort",
			ESupportType.Fulton => "Fulton",
			_ => supportType.ToString()
		};
	}

	private static RaidOpsFireSupportServerConfig CreateDefaultConfig()
	{
		return new RaidOpsFireSupportServerConfig
		{
			ConfigSchemaVersion =
				FireSupportServerConfigMigration.CurrentConfigSchemaVersion,
			Revision = 1,
			PaymentMode = nameof(PaymentMode.PhoneAuthorizations),
			PaymentSource = nameof(PaymentSource.StashRoubles),
			PaymentCurrency = nameof(PaymentCurrency.RUB),
			ServiceCurrencies = new[] { "A10", "DoublePass", "Uav", "FocusedSweep", "Extraction", "PriorityExfil", "Mortar", "Escort", "Fulton" }
				.ToDictionary(service => service, _ => "Inherit"),
			RequestCooldownSeconds = 300,
			Prices = new Dictionary<string, int>
			{
				["A10"] = 150000,
				["DoublePass"] = 250000,
				["Extraction"] = 125000,
				["PriorityExfil"] = 75000,
				["Uav"] = 50000,
				["FocusedSweep"] = 25000,
				["Mortar"] = 200000,
				["Escort"] = 300000,
				["Fulton"] = 175000
			},
			Enabled = new Dictionary<string, bool>
			{
				["A10"] = true,
				["DoublePass"] = true,
				["Extraction"] = true,
				["PriorityExfil"] = true,
				["Uav"] = true,
				["FocusedSweep"] = true,
				["Mortar"] = true,
				["Escort"] = true,
				["Fulton"] = true
			},
			AdminDashboard = new RaidOpsFireSupportServerConfig.AdminDashboardSettings
			{
				Enabled = true,
				AllowRemoteAccess = false,
				RequireTokenForLocalhost = false
			},
			PurchasePersistence = new RaidOpsFireSupportServerConfig.PurchasePersistenceSettings
			{
				Enabled = true,
				Mode = "PersistentAuthorizations",
				ConsumeOn = "AuthorizationAccepted",
				RefundFailedDispatch = true,
				MaxStoredAuthorizationsPerService = 2,
				PendingUseTimeoutSeconds = 180,
				SpendCreditsBeforeCash = true,
				AllowAutoPurchaseOnUse = true
			},
			Uav = new RaidOpsFireSupportServerConfig.UavSettings
			{
				DurationSeconds = 480,
				RangeMeters = 200f,
				ScanIntervalSeconds = 5f
			},
			FocusedSweep = new RaidOpsFireSupportServerConfig.UavSettings
			{
				DurationSeconds = 90,
				RangeMeters = 100f,
				ScanIntervalSeconds = 0.75f
			},
			Extraction = new RaidOpsFireSupportServerConfig.ExtractionSettings
			{
				DispatchDelaySeconds =
					FireSupportServerConfigMigration
						.LegacyStandardExtractionDispatchDelaySeconds,
				WaitTimeSeconds = 30,
				ExtractTimeSeconds = 10f,
				SpeedMultiplier = 1f
			},
			PriorityExfil = new RaidOpsFireSupportServerConfig.CargoSettings
			{
				GridWidth = 0,
				GridHeight = 0,
				DispatchDelaySeconds = 3f,
				WaitTimeSeconds = 20,
				ExtractTimeSeconds = 10f,
				SpeedMultiplier = 1.35f
			},
			A10 = new RaidOpsFireSupportServerConfig.A10Settings(),
			DoublePass = new RaidOpsFireSupportServerConfig.A10Settings
			{
				SecondPassDelaySeconds = 14f
			},
		};
	}
}
