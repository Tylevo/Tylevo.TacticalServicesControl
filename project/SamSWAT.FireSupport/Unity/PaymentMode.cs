namespace SamSWAT.FireSupport.ArysReloaded.Unity;

/// <summary>
/// TSC deploys only with TerraGroup phone authorizations. The value stays in
/// saved configs and Fika packets, so its number never changes. The retired
/// DirectRadial (0) and Hybrid (2) modes belonged to the old YY radial menu;
/// old configs and packets that hold them are read as PhoneAuthorizations.
/// </summary>
public enum PaymentMode
{
	PhoneAuthorizations = 1
}
