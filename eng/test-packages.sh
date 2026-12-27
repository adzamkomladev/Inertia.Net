#!/usr/bin/env bash
# Exercise the exact release feed outside the checkout, without project references or a populated package cache.
set -euo pipefail
export INERTIA_PACKAGE_FEED="$(realpath "${1:?package directory}")"
version=${2:?package version}
root=$PWD
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
export DOTNET_CLI_HOME="$work/home" NUGET_PACKAGES="$work/packages"
cp eng/NuGet.Packed.Config "$work/NuGet.Config"
cp global.json "$work/"
cd "$work"

dotnet new install "$INERTIA_PACKAGE_FEED/Inertia.Net.Templates.$version.nupkg"
bash "$root/eng/audit-starters.sh" "$root/artifacts/starter-audits"
dotnet new inertia -n Push11 --framework vue --tfm net11.0 --push
dotnet build Push11 -c Release -warnaserror
dotnet new inertia -n Starter --framework react --live sse
cd Starter
grep -Fq "Include=\"Inertia.Net\" Version=\"$version\"" Starter.csproj
dotnet build -c Release -warnaserror
dotnet new inertia-crud --entity Category --plural Categories --framework react
test -f CategoryEndpoints.cs
sed -i 's/^var app = builder.Build();/builder.Services.AddSingleton<CategoryStore>();\n&/; s/^app.Run();/app.MapCategories();\n&/' Program.cs
sed -i 's/^\(\s*\)internal sealed partial class AppJsonContext/\1[JsonSerializable(typeof(CategoriesIndexPage))]\n\1[JsonSerializable(typeof(CategoriesFormPage))]\n\1[JsonSerializable(typeof(CategoryInput))]\n&/' Program.cs
dotnet build -c Release -warnaserror -p:InertiaGenerateTypesOnBuild=true
grep -Fq "'Categories/Form'" ClientApp/types/inertia.d.ts

# Exercise the packaged worker sources and the optional companion without a registry dependency.
cd "$work"
cd FieldNotes
test -f pwa-lib/worker.ts
test -f pwa-lib/push.ts
test -f wwwroot/icons/512.png
dotnet build -c Release -warnaserror
npm ci --no-fund --no-audit
npm run build
test -s wwwroot/sw.js
test -s wwwroot/pwa/alerts.js

# Reference every library at the exact release version, including the native SSR packages.
cd "$work"
mkdir Optional
cd Optional
{
  echo '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFrameworks>net10.0;net11.0</TargetFrameworks></PropertyGroup><ItemGroup>'
  for package in "$INERTIA_PACKAGE_FEED"/Inertia.Net*."$version".nupkg; do
    id=$(basename "$package" ".$version.nupkg")
    [[ $id == Inertia.Net.Templates ]] && continue
    echo "<PackageReference Include=\"$id\" Version=\"[$version]\" />"
  done
  echo '</ItemGroup></Project>'
} > Optional.csproj
dotnet build -c Release -warnaserror
