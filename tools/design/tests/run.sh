#!/bin/sh
# Builds, then runs every test in four parts at the same time. Prints a line a part, and what failed.
#   --no-restore   when no package changed     --drive   and the page's drive (drive.mjs), in three parts, beside them
cd "$(dirname "$0")/.." || exit 2
out=$(mktemp -d); n=0; restore=; drive=
for a in "$@"; do case $a in --no-restore) restore=$a;; --drive) drive=1;; *) echo "no $a"; exit 2;; esac; done
# What does not build is not tested: the last build would answer in its place.
if ! dotnet build tests/Design.Tests -m:4 $restore --nologo -v q > "$out/build" 2>&1; then grep -E "error" "$out/build" | sort -u | head -30; echo "It does not build: nothing was tested."; rm -r "$out"; exit 1; fi
rm "$out/build"
for f in "~StateTests|FullyQualifiedName~AreaTests|FullyQualifiedName~CourierTests" "~PageTests|FullyQualifiedName~ProgramTests|FullyQualifiedName~OwnFolderTests" "~ItemToolTests|FullyQualifiedName~AnswerTests" \
  "!~StateTests&FullyQualifiedName!~AreaTests&FullyQualifiedName!~CourierTests&FullyQualifiedName!~PageTests&FullyQualifiedName!~ProgramTests&FullyQualifiedName!~OwnFolderTests&FullyQualifiedName!~ItemToolTests&FullyQualifiedName!~AnswerTests"; do
  n=$((n+1)); dotnet vstest tests/Design.Tests/bin/Debug/net11.0/Design.Tests.dll --TestCaseFilter:"FullyQualifiedName$f" > "$out/$n" 2>&1 &
done
[ -z "$drive" ] || for part in desk held phone; do { DRIVE=$part node tests/drive.mjs > "$out/$part" 2>&1 || echo "Failed! the drive, $part" >> "$out/$part"; } & done
wait
[ -z "$drive" ] || grep -hvE "^ok " "$out/desk" "$out/held" "$out/phone"
cat "$out"/* | grep -E "^(Passed|Failed)!"
grep -h -A9 -E "^\s+Failed " "$out"/* | cut -c1-500 | head -120
! grep -q "^Failed!" "$out"/* && [ "$(cat "$out"/* | grep -c '^Passed!')" = 4 ]; code=$?
rm -r "$out"; exit $code
