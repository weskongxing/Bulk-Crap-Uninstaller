using BulkCrapUninstaller.Application.Configuration;
using BulkCrapUninstaller.Application.Resources;
using BulkCrapUninstaller.Application.Services;
using Klocman.Resources;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UninstallTools;

namespace BulkCrapUninstallerTests.Functions
{
    [TestClass]
    public class ApplicationListConstantsTests
    {
        private AppSettings _settings = null!;
        private ApplicationPresentationMapper _mapper = null!;

        [TestInitialize]
        public void TestInitialize()
        {
            _settings = new AppSettings
            {
                AdvancedTestCertificates = true
            };
            _mapper = new ApplicationPresentationMapper(_settings);
        }

        [TestMethod]
        public void GetApplicationCertificateText_ReturnsNoneWhenCertificateIsMissing()
        {
            var entry = new ApplicationUninstallerEntry
            {
                IsValid = true
            };

            var result = _mapper.GetCertificateText(entry);

            Assert.AreEqual(Localisable.CertificateColumn_NotFound, result);
        }

        [TestMethod]
        public void GetApplicationCertificateText_ReturnsVerifiedCertificateStatus()
        {
            var entry = new ApplicationUninstallerEntry
            {
                IsValid = true
            };
            entry.SetCertificate(null, true);

            var result = _mapper.GetCertificateText(entry);

            Assert.AreEqual(Localisable.CertificateColumn_Verified, result);
        }

        [TestMethod]
        public void GetApplicationCertificateText_ReturnsUnverifiedCertificateStatus()
        {
            var entry = new ApplicationUninstallerEntry
            {
                IsValid = true
            };
            entry.SetCertificate(null, false);

            var result = _mapper.GetCertificateText(entry);

            Assert.AreEqual(Localisable.CertificateColumn_Unverified, result);
        }

        [TestMethod]
        public void GetApplicationCertificateText_ReturnsEmptyWhenCertificateChecksAreDisabled()
        {
            var entry = new ApplicationUninstallerEntry
            {
                IsValid = true
            };
            _settings.AdvancedTestCertificates = false;

            var result = _mapper.GetCertificateText(entry);

            Assert.AreEqual(CommonStrings.Unknown, result);
        }

        [TestMethod]
        public void GetApplicationIntegrityText_ReturnsGoodWhenEntryIsRegisteredAndValid()
        {
            var entry = new ApplicationUninstallerEntry
            {
                IsRegistered = true,
                IsValid = true
            };

            var result = _mapper.GetIntegrityValue(entry);

            Assert.AreEqual(UninstallTools.Properties.Localisation.Confidence_Good, result);
        }

        [TestMethod]
        public void GetApplicationIntegrityText_ReturnsMissingUninstallerWhenEntryIsInvalid()
        {
            var entry = new ApplicationUninstallerEntry
            {
                IsRegistered = true,
                IsValid = false
            };

            var result = _mapper.GetIntegrityValue(entry);

            Assert.AreEqual(Localisable.IntegrityColumn_Invalid, result);
        }

        [TestMethod]
        public void GetApplicationIntegrityText_ReturnsMissingRegistryWhenEntryIsUnregistered()
        {
            var entry = new ApplicationUninstallerEntry
            {
                IsRegistered = false,
                IsValid = true
            };

            var result = _mapper.GetIntegrityValue(entry);

            Assert.AreEqual(Localisable.IntegrityColumn_Unregistered, result);
        }

        [TestMethod]
        public void GetApplicationIntegrityText_ReturnsMissingRegistryWhenEntryIsOrphaned()
        {
            var entry = new ApplicationUninstallerEntry
            {
                IsRegistered = true,
                IsOrphaned = true,
                IsValid = true
            };

            var result = _mapper.GetIntegrityValue(entry);

            Assert.AreEqual(Localisable.IntegrityColumn_Unregistered, result);
        }

        [TestMethod]
        public void GetApplicationIntegrityText_ReturnsMissingRegistryAndUninstallerWhenBothAreMissing()
        {
            var entry = new ApplicationUninstallerEntry
            {
                IsRegistered = false,
                IsValid = false
            };

            var result = _mapper.GetIntegrityValue(entry);

            CollectionAssert.AreEqual(
                new[] { Localisable.IntegrityColumn_Invalid, Localisable.IntegrityColumn_Unregistered },
                (string[])result);
        }
    }
}
