using System;

namespace LagoVista.MediaServices.Managers
{
    public static class LagoVistaIconMcpStorageGuard
    {
        // Existing lago-icon references resolve to the shared lagoicons account.
        // Require an explicitly commissioned separate account for MCP writes.
        public static bool IsIsolatedDevAccount(string actualAccount, string configuredDevAccount)
            => !String.IsNullOrWhiteSpace(actualAccount)
                && !String.IsNullOrWhiteSpace(configuredDevAccount)
                && !String.Equals(actualAccount.Trim(), "lagoicons", StringComparison.OrdinalIgnoreCase)
                && String.Equals(actualAccount.Trim(), configuredDevAccount.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
