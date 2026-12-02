await DlssgManager.Tests.InstallationTests.RunAsync();
await DlssgManager.Tests.InstallationTests.RunFilePreviewsAsync();
await DlssgManager.Tests.InstallationTests.RunMaintenanceAsync();
await DlssgManager.Tests.AnrInstallationTests.RunAsync();
await DlssgManager.Tests.OptiScalerInstallationTests.RunAsync();
Console.WriteLine("PASS all installation transaction checks");
