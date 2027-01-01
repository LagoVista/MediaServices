using System;

namespace LagoVista.MediaServices.Managers
{
    public static class LagoVistaIconMcpStorageGuard
    {
        public static bool IsSharedCatalogAccount(string account)
            => String.Equals(account?.Trim(), "lagoicons", StringComparison.OrdinalIgnoreCase);

        public static bool IsAuthorizedMcpAccount(string actualAccount, string authorizedAccount, string legacyDevAccount = null)
        {
            // The environment-neutral setting explicitly permits the shared catalog.
            // The legacy setting still permits only a separate account.
            if (!String.IsNullOrWhiteSpace(authorizedAccount))
                return Matches(actualAccount, authorizedAccount);

            return IsIsolatedDevAccount(actualAccount, legacyDevAccount);
        }

        public static bool IsIsolatedDevAccount(string actualAccount, string configuredDevAccount)
            => !IsSharedCatalogAccount(actualAccount) && Matches(actualAccount, configuredDevAccount);

        private static bool Matches(string actualAccount, string configuredAccount)
            => !String.IsNullOrWhiteSpace(actualAccount)
                && !String.IsNullOrWhiteSpace(configuredAccount)
                && String.Equals(actualAccount.Trim(), configuredAccount.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
