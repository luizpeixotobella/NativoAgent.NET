# Build, deploy and rollback

This is **source code**, not a signed installer. Always build and test in a separate folder before replacing a running relay or worker.

## Local builds

```bash
dotnet build src/NativoAgent/NativoAgent.csproj -c Release
dotnet build src/NativoRelay.Server/NativoRelay.Server.csproj -c Release
dotnet build src/NativoRelay.Worker/NativoRelay.Worker.csproj -c Release
```

For Windows MAUI on a Windows machine with the relevant .NET MAUI workloads, build `apps/NativoAgent.Mobile/NativoAgent.Mobile.csproj -f net10.0-windows10.0.19041.0`. Android requires the Android SDK and JDK as well.

## Backup and staging

1. Copy the old service binaries and the private chat storage to a protected backup location.
2. Keep tokens, OAuth profiles and memory **outside** the repo and outside published ZIP files.
3. Publish the new server to a *new directory*, perform local health checks, and only then schedule a service cutover.
4. Check `/api/health` and use an authenticated chat smoke test. Restore the old binary directory if validation fails.
5. Test the new worker separately. Do not stop working GPU servers/VMs merely to update the worker.

The public package deliberately contains no personal hostnames, account IDs, tokens, private memory, service unit files, or signing keys. The public MAUI application ID differs from earlier personal builds and will appear as a separate application.
