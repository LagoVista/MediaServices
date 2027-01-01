using LagoVista.MediaServices.Managers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public class LagoVistaIconMcpStorageGuardTests
    {
        [TestMethod]
        public void WritesRequireAnExplicitMatchingSeparateStorageAccount()
        {
            Assert.IsFalse(LagoVistaIconMcpStorageGuard.IsIsolatedDevAccount(null, "iconsdev"));
            Assert.IsFalse(LagoVistaIconMcpStorageGuard.IsIsolatedDevAccount("iconsdev", null));
            Assert.IsFalse(LagoVistaIconMcpStorageGuard.IsIsolatedDevAccount("lagoicons", "lagoicons"));
            Assert.IsFalse(LagoVistaIconMcpStorageGuard.IsIsolatedDevAccount("LAGOICONS", "lagoicons"));
            Assert.IsFalse(LagoVistaIconMcpStorageGuard.IsIsolatedDevAccount("iconslive", "iconsdev"));
            Assert.IsTrue(LagoVistaIconMcpStorageGuard.IsIsolatedDevAccount("iconsdev", "iconsdev"));
        }

        [TestMethod]
        public void SharedCatalogRequiresExplicitMatchingAuthorization()
        {
            Assert.IsTrue(LagoVistaIconMcpStorageGuard.IsAuthorizedMcpAccount("lagoicons", "lagoicons"));
            Assert.IsTrue(LagoVistaIconMcpStorageGuard.IsAuthorizedMcpAccount("LAGOICONS", " lagoicons "));
            Assert.IsFalse(LagoVistaIconMcpStorageGuard.IsAuthorizedMcpAccount("lagoicons", null, "lagoicons"));
            Assert.IsFalse(LagoVistaIconMcpStorageGuard.IsAuthorizedMcpAccount("lagoicons", "iconsdev"));
            Assert.IsFalse(LagoVistaIconMcpStorageGuard.IsAuthorizedMcpAccount("iconslive", "lagoicons"));
            Assert.IsFalse(LagoVistaIconMcpStorageGuard.IsAuthorizedMcpAccount(null, "lagoicons"));
            Assert.IsFalse(LagoVistaIconMcpStorageGuard.IsAuthorizedMcpAccount("lagoicons", null));
        }

        [TestMethod]
        public void LegacyIsolatedConfigurationRemainsCompatibleButCannotOverrideAuthorization()
        {
            Assert.IsTrue(LagoVistaIconMcpStorageGuard.IsAuthorizedMcpAccount("iconsdev", null, "iconsdev"));
            Assert.IsFalse(LagoVistaIconMcpStorageGuard.IsAuthorizedMcpAccount("iconsdev", "lagoicons", "iconsdev"));
            Assert.IsFalse(LagoVistaIconMcpStorageGuard.IsAuthorizedMcpAccount("iconslive", null, "iconsdev"));
        }
    }
}
