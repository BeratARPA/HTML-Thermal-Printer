# Contributing

Reports and pull requests are welcome, in English or Turkish. When a receipt prints wrong, the receipt itself, the name of the printer and a photo of the paper help the most.

The project is meant to stay small: a printing layer with one dependency, not a browser. Large changes are best discussed in an [issue](https://github.com/BeratARPA/HTML-Thermal-Printer/issues) first.

## Where things are

| Folder | |
|---|---|
| `PrintHTML.Core` | The library. A receipt goes through `Templates`, `Markup` (HTML, tags and CSS), `Rendering` (layout) and `Printing` (driver, ESC/POS and network). `Services` and `Helpers` are what other programs use. |
| `PrintHTML` | The app: the window, the command line (`Cli.cs`) and the print service (`PrintServer.cs`). The texts of the windows are in `Texts.cs`, in English and Turkish; the command line and the service answer in English. |
| `PrintHTML.Tests` | The tests. A fixed bug gets one in `RegressionTests.cs`. |

## Build and test

```bash
dotnet build -c Release
dotnet test -c Release
```

This needs the .NET 10 SDK or Visual Studio 2026; Visual Studio 2022 is too old. The tests run on Windows, once with .NET Framework and once with .NET 10. Every push to `master` and every pull request is built and tested on GitHub too, and the finished program and pictures of all samples can be downloaded from the run.

## Publish a version

1. Raise `Version` in `Directory.Build.props` and add a section with the same number to `CHANGELOG.md`.
2. Open [Actions → Release](https://github.com/BeratARPA/HTML-Thermal-Printer/actions/workflows/release.yml) and press **Run workflow**.

The workflow builds and tests `master` once more, publishes the release `V<version>` with the text of the changelog and the files, and sends the package to nuget.org.

nuget.org has to trust the workflow once. Sign in, open [Trusted Publishing](https://www.nuget.org/account/trustedpublishing) and create a policy with any name, the repository owner `BeratARPA`, the repository `HTML-Thermal-Printer`, the workflow file `release.yml`, the scope **Push** and the package `PrintHTML.Core`. The environment stays empty. If the job **NuGet package** failed because the policy was missing, create it and press **Re-run failed jobs**.
