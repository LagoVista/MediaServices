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
    }
}
