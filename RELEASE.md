# Releases

## 1.0.0

[Available on NuGet](https://www.nuget.org/packages/EdgeSync.SequenceGuard/1.0.0). The first release includes a thread-safe sequence window, independent delay and clock flags, and XML API documentation for .NET 8.

The original package was uploaded before this repository was initialized. Do not push it again. The source integration test uses a local MQTT broker with deliberately repeated input. It does not simulate physical hardware, durable broker recovery or long-running field workloads.

## Future releases

1. Choose an unused version. Update Directory.Build.props, package release notes and README installation instructions. Keep the README example and expected output in sync.
2. Run `bash verify.sh` with .NET 8, Bash, awk and diff. It packs the library, checks the README in an isolated consumer, runs tests and checks the MQTT demo.
3. Confirm the same checks pass on the main branch in GitHub Actions. Before using tag-based publication, configure the GitHub environment named `nuget` and the NuGet trusted publishing policy for this repository, workflow `publish.yml` and that environment.
4. Tag only the tested commit with the new version prefixed by v. A matching release tag triggers the publish workflow. Check the workflow result and verify the new version from a clean NuGet.org install once indexed.
