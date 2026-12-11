using System;
using System.Collections.Generic;
using Fika.Core.Networking.LiteNetLib.Utils;
using SamSWAT.FireSupport.ArysReloaded.Unity;

namespace SamSWAT.FireSupport.ArysReloaded.Fika;

public class FireSupportSettingsPacket : INetSerializable
{
	public bool IsRequest;
	public int Revision;
	public int StrafeCostRoubles;
	public int DoubleStrafeCostRoubles;
	public int ExtractionCostRoubles;
	public int PriorityExfilCostRoubles;
	public int UavCostRoubles;
	public int FocusedSweepCostRoubles;
	/// <summary>Sent in the version 4 tail, after the service currencies.</summary>
	public int MortarCostRoubles;
	public bool EnablePriorityExfil;
	public bool EnableDoublePass;
	public bool EnableFocusedSweep;
	/// <summary>Sent in the version 4 tail. True only when the host can start Mortar strikes.</summary>
	public bool EnableMortar;
	public int UavDurationSeconds;
	public float UavScanIntervalSeconds;
	public float UavRangeMeters;
	public int FocusedSweepDurationSeconds;
	public float FocusedSweepScanIntervalSeconds;
	public float FocusedSweepRangeMeters;
	public float DoubleStrafeSecondPassDelaySeconds;
	public float ExtractionDispatchDelaySeconds;
	public int HelicopterWaitTimeSeconds;
	public float ExtractionExtractTimeSeconds;
	public float HelicopterSpeedMultiplier;
	public float PriorityExfilDispatchDelaySeconds;
	public int PriorityExfilHelicopterWaitTimeSeconds;
	public float PriorityExfilExtractTimeSeconds;
	public float PriorityExfilHelicopterSpeedMultiplier;
	public int RequestCooldownSeconds;
	public PaymentMode PaymentMode;
	public PaymentSource PaymentSource = global::SamSWAT.FireSupport.ArysReloaded.Unity.PaymentSource.StashRoubles;
	public string ServerConfigUrl;
	public PaymentCurrency PaymentCurrency;
	public Dictionary<string, string> ServiceCurrencies = new();
	/// <summary>The tail that a version 3 host writes: its version and six service currencies.</summary>
	public const int ServiceCurrencyOnlyTailBytes = 7 * sizeof(int);
	/// <summary>Added in version 4: Mortar currency, Mortar price and Mortar switch.</summary>
	public const int MortarTailBytes = 2 * sizeof(int) + sizeof(bool);
	/// <summary>The full tail that this version writes after the legacy version slot.</summary>
	public const int ServiceCurrencyTailBytes = ServiceCurrencyOnlyTailBytes + MortarTailBytes;
	private static readonly ESupportType[] s_services = { ESupportType.Strafe, ESupportType.DoubleStrafe,
		ESupportType.Uav, ESupportType.FocusedSweep, ESupportType.Extract, ESupportType.PriorityExfil };
	public int ServiceSemanticsVersion = FireSupportServiceSemantics.CurrentVersion;

	public FireSupportSettingsPacket()
	{
	}

	public static FireSupportSettingsPacket CreateRequest()
	{
		return new FireSupportSettingsPacket
		{
			IsRequest = true
		};
	}

	public void Serialize(NetDataWriter writer)
	{
		writer.Put(IsRequest);
		writer.Put(Revision);
		writer.Put(StrafeCostRoubles);
		writer.Put(DoubleStrafeCostRoubles);
		writer.Put(ExtractionCostRoubles);
		writer.Put(PriorityExfilCostRoubles);
		writer.Put(UavCostRoubles);
		writer.Put(FocusedSweepCostRoubles);
		writer.Put(EnablePriorityExfil);
		writer.Put(EnableDoublePass);
		writer.Put(EnableFocusedSweep);
		writer.Put(UavDurationSeconds);
		writer.Put(UavScanIntervalSeconds);
		writer.Put(UavRangeMeters);
		writer.Put(FocusedSweepDurationSeconds);
		writer.Put(FocusedSweepScanIntervalSeconds);
		writer.Put(FocusedSweepRangeMeters);
		writer.Put(DoubleStrafeSecondPassDelaySeconds);
		writer.Put(ExtractionDispatchDelaySeconds);
		writer.Put(HelicopterWaitTimeSeconds);
		writer.Put(ExtractionExtractTimeSeconds);
		writer.Put(HelicopterSpeedMultiplier);
		writer.Put(PriorityExfilDispatchDelaySeconds);
		writer.Put(PriorityExfilHelicopterWaitTimeSeconds);
		writer.Put(PriorityExfilExtractTimeSeconds);
		writer.Put(PriorityExfilHelicopterSpeedMultiplier);
		writer.Put(RequestCooldownSeconds);
		writer.Put((int)PaymentMode);
		// Keep the original four-byte field and StashRoubles wire value (1).
		// Legacy wallet selections are no longer active runtime choices.
		writer.Put((int)global::SamSWAT.FireSupport.ArysReloaded.Unity.PaymentSource.StashRoubles);
		writer.Put(ServerConfigUrl ?? string.Empty);
		writer.Put((int)PaymentCurrency);
		// Legacy readers must see unsupported progression semantics before they
		// can spend carried cash using a misinterpreted global currency.
		writer.Put(ServiceSemanticsVersion >= FireSupportServiceSemantics.ServiceCurrencyVersion
			? FireSupportServiceSemantics.LegacyVersion : ServiceSemanticsVersion);
		if (ServiceSemanticsVersion >= FireSupportServiceSemantics.ServiceCurrencyVersion)
		{
			writer.Put(ServiceSemanticsVersion);
			foreach (ESupportType type in s_services)
			{
				string code = ServicePaymentPolicy.GetCurrencyCode(PaymentCurrency.ToString(), ServiceCurrencies, type);
				writer.Put(PaymentCurrencyInfo.TryParse(code, out PaymentCurrency currency) ? (int)currency : -1);
			}

			if (FireSupportServiceSemantics.SupportsMortar(ServiceSemanticsVersion))
			{
				string mortarCode = ServicePaymentPolicy.GetCurrencyCode(
					PaymentCurrency.ToString(), ServiceCurrencies, ESupportType.Mortar);
				writer.Put(PaymentCurrencyInfo.TryParse(mortarCode, out PaymentCurrency mortarCurrency) ? (int)mortarCurrency : -1);
				writer.Put(MortarCostRoubles);
				writer.Put(EnableMortar);
			}
		}
	}

	public void Deserialize(NetDataReader reader)
	{
		IsRequest = reader.GetBool();
		Revision = reader.GetInt();
		StrafeCostRoubles = reader.GetInt();
		DoubleStrafeCostRoubles = reader.GetInt();
		ExtractionCostRoubles = reader.GetInt();
		PriorityExfilCostRoubles = reader.GetInt();
		UavCostRoubles = reader.GetInt();
		FocusedSweepCostRoubles = reader.GetInt();
		EnablePriorityExfil = reader.GetBool();
		EnableDoublePass = reader.GetBool();
		EnableFocusedSweep = reader.GetBool();
		UavDurationSeconds = reader.GetInt();
		UavScanIntervalSeconds = reader.GetFloat();
		UavRangeMeters = reader.GetFloat();
		FocusedSweepDurationSeconds = reader.GetInt();
		FocusedSweepScanIntervalSeconds = reader.GetFloat();
		FocusedSweepRangeMeters = reader.GetFloat();
		DoubleStrafeSecondPassDelaySeconds = reader.GetFloat();
		ExtractionDispatchDelaySeconds = reader.GetFloat();
		HelicopterWaitTimeSeconds = reader.GetInt();
		ExtractionExtractTimeSeconds = reader.GetFloat();
		HelicopterSpeedMultiplier = reader.GetFloat();
		PriorityExfilDispatchDelaySeconds = reader.GetFloat();
		PriorityExfilHelicopterWaitTimeSeconds = reader.GetInt();
		PriorityExfilExtractTimeSeconds = reader.GetFloat();
		PriorityExfilHelicopterSpeedMultiplier = reader.GetFloat();
		RequestCooldownSeconds = reader.GetInt();
		PaymentMode = (PaymentMode)reader.GetInt();
		// Consume the legacy wallet selector without allowing an older peer
		// to reactivate carried-currency spending or shift the following fields.
		reader.GetInt();
		PaymentSource = global::SamSWAT.FireSupport.ArysReloaded.Unity.PaymentSource.StashRoubles;
		ServerConfigUrl = reader.GetString();
		PaymentCurrency = reader.AvailableBytes >= sizeof(int)
			? (PaymentCurrency)reader.GetInt()
			: global::SamSWAT.FireSupport.ArysReloaded.Unity.PaymentCurrency.RUB;
		ServiceSemanticsVersion = reader.AvailableBytes >= sizeof(int)
			? reader.GetInt()
			: FireSupportServiceSemantics.LegacyVersion;
		ServiceCurrencies = new Dictionary<string, string>();
		MortarCostRoubles = 0;
		EnableMortar = false;
		if (reader.AvailableBytes != 0)
		{
			bool hasMortarTail = reader.AvailableBytes == ServiceCurrencyTailBytes;
			if (!hasMortarTail && reader.AvailableBytes != ServiceCurrencyOnlyTailBytes)
				throw new InvalidOperationException("Invalid TSC currency settings payload.");
			int advertisedSemantics = reader.GetInt();
			bool valid = FireSupportServiceSemantics.SupportsServiceCurrencies(advertisedSemantics) &&
				hasMortarTail == FireSupportServiceSemantics.SupportsMortar(advertisedSemantics);
			foreach (ESupportType type in s_services)
			{
				PaymentCurrency currency = (PaymentCurrency)reader.GetInt();
				valid &= PaymentCurrencyInfo.TryParse(currency.ToString(), out _);
				ServiceCurrencies[ServicePaymentPolicy.GetServiceKey(type)] = currency.ToString();
			}
			if (hasMortarTail)
			{
				PaymentCurrency mortarCurrency = (PaymentCurrency)reader.GetInt();
				valid &= PaymentCurrencyInfo.TryParse(mortarCurrency.ToString(), out _);
				ServiceCurrencies[ServicePaymentPolicy.GetServiceKey(ESupportType.Mortar)] = mortarCurrency.ToString();
				MortarCostRoubles = reader.GetInt();
				EnableMortar = reader.GetBool();
			}
			// A version 3 host has no Mortar tail. Its settings read as legacy, so
			// services stay locked until every peer runs the same TSC version.
			ServiceSemanticsVersion = valid ? advertisedSemantics : FireSupportServiceSemantics.LegacyVersion;
		}
		if (!PaymentCurrencyInfo.TryParse(PaymentCurrency.ToString(), out _))
			ServiceSemanticsVersion = FireSupportServiceSemantics.LegacyVersion;
	}
}
