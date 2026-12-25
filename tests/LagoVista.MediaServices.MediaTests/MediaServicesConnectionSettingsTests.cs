using System.Collections.Generic;
using LagoVista.MediaServices.CloudRepos;
using Microsoft.Extensions.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LagoVista.MediaServices.MediaTests
{
    [TestClass]
    public class MediaServicesConnectionSettingsTests
    {
        [TestMethod]
        public void IconStorageReadsDedicatedConfigurationSection()
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["IconStorageConnection:AccountId"] = "lagoicons",
                ["IconStorageConnection:AccessKey"] = "test-icon-key",
                ["SemanticIcons:AuthorizedMcpStorageAccount"] = "lagoicons",
                ["AccountId"] = "unrelated",
                ["AccessKey"] = "unrelated-key",
                ["DefaultTableStorage:Name"] = "table-storage",
                ["DefaultTableStorage:AccessKey"] = "test-table-key"
            }).Build();

            var settings = new MediaServicesConnectionSettings(configuration);

            Assert.AreEqual("lagoicons", settings.IconStorageConnection.AccountId);
            Assert.AreEqual("test-icon-key", settings.IconStorageConnection.AccessKey);
            Assert.AreEqual("lagoicons", settings.AuthorizedMcpStorageAccount);
            Assert.AreEqual("table-storage", settings.MediaStorageConnection.AccountId);
            Assert.AreEqual("test-table-key", settings.MediaStorageConnection.AccessKey);
        }

        [TestMethod]
        public void MissingIconStorageDoesNotSelectUnrelatedCredentials()
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["AccountId"] = "unrelated",
                ["AccessKey"] = "unrelated-key",
                ["DefaultTableStorage:Name"] = "table-storage",
                ["DefaultTableStorage:AccessKey"] = "test-table-key"
            }).Build();

            var settings = new MediaServicesConnectionSettings(configuration);

            Assert.IsNull(settings.IconStorageConnection.AccountId);
            Assert.IsNull(settings.IconStorageConnection.AccessKey);
            Assert.IsNull(settings.AuthorizedMcpStorageAccount);
        }
    }
}
