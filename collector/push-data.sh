#!/usr/bin/env bash
# Uploads finished daily count files to the private data repo. Run by estatekeeper-push.timer as the service account.
# Usage: push-data.sh <collector data folder> <data repo clone>
# Today's file (UTC) is still being written, so it waits for tomorrow. A file is moved to sent/ only after the push works,
# so a failed day is simply tried again next time.
set -euo pipefail

DATA=$(realpath "${1:?data folder}")
REPO=$(realpath "${2:?data repo clone}")
today="counts-$(date -u +%F).csv"

shopt -s nullglob
files=()
for f in "$DATA"/counts-*.csv; do
  [[ $(basename "$f") == "$today" ]] || files+=("$f")
done
if [[ ${#files[@]} -eq 0 ]]; then
  echo "Nothing to upload."
  exit 0
fi

cd "$REPO"
git fetch -q origin
if git rev-parse -q --verify origin/main >/dev/null; then
  git checkout -q -B main origin/main
fi

for f in "${files[@]}"; do
  name=$(basename "$f")
  year=${name:7:4}
  mkdir -p "counts/$year"
  gzip -9 -n -c "$f" > "counts/$year/$name.gz"
  git add "counts/$year/$name.gz"
done

if ! git diff --cached --quiet; then
  git commit -q -m "Add counts: $(printf '%s ' "${files[@]##*/}")"
  git push -q origin HEAD:main
fi

mkdir -p "$DATA/sent"
mv "${files[@]}" "$DATA/sent/"
# Keep 30 days of local copies.
find "$DATA/sent" -name 'counts-*.csv' -mtime +30 -delete
echo "Uploaded ${#files[@]} file(s)."
