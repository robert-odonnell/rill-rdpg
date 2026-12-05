#!/usr/bin/env bash
# Builds the tiny-language example the way a consumer would: from the packed
# Rdpg.SourceGenerator package alone (Rdpg.Runtime comes as its dependency), then runs it.
# Usage: eng/package-smoke.sh <directory with the .nupkg files> <version>
set -euo pipefail
packages="$(cd "$1" && pwd)"
version="$2"
here="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

cp "$here"/examples/tiny-language/*.cs "$here"/examples/tiny-language/*.ebnf "$work"/
cat > "$work/nuget.config" <<XML
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="$packages" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
XML
cat > "$work/Smoke.csproj" <<XML
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Rdpg.SourceGenerator" Version="$version" />
    <AdditionalFiles Include="TinyLanguage.ebnf" />
  </ItemGroup>
</Project>
XML
# Run from an empty directory so no Directory.Build.props of this repository applies.
cd "$work"
dotnet build --nologo -v q
output="$(dotnet run --no-build -- "let x = 1 + 2 * 3; print -x;")"
echo "$output"
# The generated parser read the whole program: a tree with both statements and no errors.
[[ "$output" == Program* && "$output" == *"Let 'let'"* && "$output" == *"Print 'print'"* && "$output" != *"error at"* ]] \
  || { echo "package smoke test: the generated parser did not read the program" >&2; exit 1; }
echo "package smoke test passed"
