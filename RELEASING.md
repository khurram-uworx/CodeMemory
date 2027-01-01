# Releasing CodeMemory (ASP.NET Host / Container)

This repo releases the **ASP.NET host/container** (`ghcr.io/khurram-uworx/codememory`).
Core library/MCP/npm releases live in [`uworxltd/CodeMemory`](https://github.com/uworxltd/CodeMemory).

## When to release

- When upstream core (`CodeMemory` NuGet / `uworxltd/CodeMemory`) ships changes this host should pick up.
- When host-only changes land (dashboard, storage/providers, Docker/compose, config, hosting).

Prefer aligning the host version with the consumed core `CodeMemory` NuGet version when releasing for an upstream core update.

## Steps

### 1. Update core dependency (if upstream changed)

```bash
dotnet add src/CodeMemory.AspNet/CodeMemory.AspNet.csproj package CodeMemory --version <X.Y.Z>
dotnet add src/CodeMemory.AspNet.Extensions/CodeMemory.AspNet.Extensions.csproj package CodeMemory --version <X.Y.Z>
dotnet add tests/CodeMemory.Tests/CodeMemory.Tests.csproj package CodeMemory --version <X.Y.Z>
```

Also update any host/package references as needed.

### 2. Bump host version

Update `src/CodeMemory.AspNet/CodeMemory.AspNet.csproj`:

- `<Version>`
- `<FileVersion>`
- `<InformationalVersion>`

### 3. Verify

```bash
dotnet build CodeMemory.slnx -c Release
dotnet test CodeMemory.slnx -c Release --filter "Category!=Integration"
```

(Confirm before running long tests.)

Optional smoke:

```bash
dotnet run --project src/CodeMemory.AspNet
# open http://localhost:4792/ and confirm /health, dashboard, MCP endpoint
```

### 4. Tag and push

```bash
git tag v<X.Y.Z>
git push origin v<X.Y.Z>
```

This triggers `.github/workflows/cd.yml` to build and push the Docker image:

- `ghcr.io/khurram-uworx/codememory:latest`
- `ghcr.io/khurram-uworx/codememory:v<X.Y.Z>`

### 5. Manual Docker publish (optional)

`.github/workflows/docker.yml` supports manual dispatch with a custom image tag.

## Notes

- Docker build uses `src/CodeMemory.AspNet/Dockerfile`.
- This repo does **not** publish MCP binaries or npm packages; those are released from `uworxltd/CodeMemory`.
- If core has breaking changes, fix host compatibility before tagging.
