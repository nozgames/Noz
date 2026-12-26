#!/bin/sh
# A version for the games: tests, then the library and its launcher in a folder, from where `design.cmd update`
# in a game takes it. Only from what is committed. Put what is new in docs/versions.md and the number in
# src/Design/Design.csproj first.
#   sh release.sh [--untested] [folder]     else the one of `git config design.release`, else release/ (not in git)
# --untested leaves out the tests, which run on main anyway; the try in a made-up game below is never left out.
cd "$(dirname "$0")" || exit 2
untested=; [ "$1" != --untested ] || { untested=1; shift; }
case $1 in -*) echo "no $1"; exit 2;; esac
to=${1:-$(git config design.release)}; to=${to:-$PWD/release}; to=$(cygpath -m "$to")
# What is there is replaced: only ever a version.
[ ! -e "$to" ] || [ -f "$to/version.txt" ] || [ -z "$(ls -A "$to")" ] || { echo "$to is no folder of versions."; exit 1; }
version=$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' src/Design/Design.csproj)
[ -z "$(git status --porcelain -- src docs/versions.md)" ] || { echo "Commit src and docs/versions.md first."; exit 1; }
grep -q "^## $version" docs/versions.md || { echo "docs/versions.md says nothing of $version."; exit 1; }
[ "$(sed -n 1p "$to/version.txt" 2>/dev/null)" != "$version" ] || { echo "$version is out already: give src/Design/Design.csproj the next number."; exit 1; }
[ -n "$untested" ] || sh tests/run.sh --no-restore --drive || exit 1
rm -rf release.new; dotnet build src/Design/Design.csproj -c Release -o release.new/build -p:CopyLocalLockFileAssemblies=true --no-restore -m:4 --nologo -v q || exit 1
mkdir -p release.new/engine
cp release.new/build/*.dll src/launch/design.cmd src/launch/design.ps1 src/launch/Design.props docs/versions.md release.new/engine/ || exit 1
cp release.new/build/runtimes/win/lib/net*/*.dll release.new/engine/ || exit 1
printf '%s\n%s\n' "$version" "$(git log -1 --format=%h -- .)" > release.new/engine/version.txt
cygpath -w "$to" > release.new/engine/from.txt
# Tried as a game has it, before it is out: a tool, the check, and the tools' server.
game=$(mktemp -d); mkdir -p "$game/tools/DesignSite"; cp -r sample/design "$game/"; rm -rf "$game/design/items"; cp -r release.new/engine "$game/tools/DesignSite/"
cp sample/tools/DesignSite/Marbles.cs "$game/tools/DesignSite/"; cp docs/new-game/design.cmd "$game/"
echo '<Project Sdk="Microsoft.NET.Sdk"><Import Project="engine/Design.props" /><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>' > "$game/tools/DesignSite/DesignSite.csproj"
# Its own, as a game has one: what somebody left in the temp folder above it is not looked for.
echo '<Project />' > "$game/Directory.Build.props"
# With a dotnet that warns on its errors' side, as it does on a busy PC: that is no failure.
mkdir "$game/warns"; printf '@echo off\r\necho a warning 1>&2\r\n"%s" %%*\r\n' "$(cygpath -w "$(command -v dotnet)")" > "$game/warns/dotnet.cmd"
PATH="$game/warns:$PATH" "$game/design.cmd" check && "$game/design.cmd" todo "Try it" --page play.push > /dev/null &&
  mkdir -p "$game/artifacts/notes/1" && echo "A note" > "$game/artifacts/notes/1/note.md" && cp sample/design/images/play.everything/main.png "$game/artifacts/notes/1/marked.png" &&
  "$game/design.cmd" todo --feedback 1 --page play.push > /dev/null && ls "$game"/artifacts/design/items/*/marked.jpg > /dev/null &&
  (echo '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"release","version":"1"}}}'; sleep 3) | "$game/design.cmd" mcp 2>&1 | grep -q '"name":"design"'
good=$?
# And with the site in a folder of its own, out of the game (docs/own-folder.md): a number of the game's through $(GameFolder).
if [ $good = 0 ]; then
  own=$(mktemp -d); mv "$game/design" "$own/content"; mv "$game/tools/DesignSite" "$own/src"; mkdir "$own/wwwroot"; mv "$own/content/images" "$own/wwwroot/"
  rm -rf "$own"/content/items "$own"/src/obj "$game/artifacts" "$game/tools"; mkdir -p "$game/data"
  echo '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>' > "$game/data/Data.csproj"; echo 'public static class Data { }' > "$game/data/Data.cs"
  sed -i 's|</Project>$|<ItemGroup><ProjectReference Include="$(GameFolder)/data/Data.csproj" /></ItemGroup></Project>|' "$own/src/DesignSite.csproj"
  sed "s|=FOLDER|=$(cygpath -w "$own" | sed 's|\\|\\\\|g')|" docs/own-folder/design.cmd > "$game/design.cmd"
  cp docs/own-folder/gitignore "$own/.gitignore"; cp docs/own-folder/Directory.Build.props "$own/"; git -C "$own" init -q -b main && git -C "$own" add -A 2>/dev/null && git -C "$own" commit -q -m "The site" &&
    "$game/design.cmd" convert && "$game/design.cmd" check && "$game/design.cmd" todo "Try this" --page play.push > /dev/null && [ -f "$own/content/items/try.json" ] && [ -z "$(git -C "$own" status --porcelain)" ] &&
    "$game/design.cmd" --no-browser && [ "$(LC_ALL=C ls -A "$own" | tr '\n' ' ')" = ".git .gitignore Directory.Build.props artifacts content src wwwroot " ] && [ ! -d "$own/src/obj" ] && [ ! -d "$game/design" ]
  good=$?; "$game/design.cmd" --stop; rm -rf "$own"
fi
rm -rf "$game"
[ $good = 0 ] || { echo "Not out: it does not work in a game (release.new is as it was tried)."; exit 1; }
rm -rf "$to"; mkdir -p "$(dirname "$to")"; mv release.new/engine "$to"; rm -rf release.new
echo "$version is out, in $to: design.cmd update in a game takes it."
