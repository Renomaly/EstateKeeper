#!/usr/bin/env bash
# Uploads finished daily count files to the private data repo. Run by estatekeeper-push.timer as the service account.
# Usage: push-data.sh <collector data folder> <data repo clone>
# Today's file (UTC) is still being written, so it waits for tomorrow. A file is moved to sent/ only after the push works,
# so a failed day is simply tried again next time. The collector's status.json goes up every time, even on a day with
# no finished files, so the data repo's health check can tell the collector is alive.
set -euo pipefail

DATA=$(realpath "${1:?data folder}")
REPO=$(realpath "${2:?data repo clone}")
today="counts-$(date -u +%F).csv"

shopt -s nullglob
files=()
for f in "$DATA"/counts-*.csv; do
  [[ $(basename "$f") == "$today" ]] || files+=("$f")
done
cd "$REPO"
git fetch -q origin
if git rev-parse -q --verify origin/main >/dev/null; then
  git checkout -q -B main origin/main
fi

for f in "${files[@]+"${files[@]}"}"; do
  name=$(basename "$f")
  year=${name:7:4}
  mkdir -p "counts/$year"
  gzip -9 -n -c "$f" > "counts/$year/$name.gz"
  git add "counts/$year/$name.gz"
done

if [[ -f $DATA/status.json ]]; then
  cp "$DATA/status.json" status.json
  git add status.json
fi

if ! git diff --cached --quiet; then
  if [[ ${#files[@]} -gt 0 ]]; then
    message="Add counts: $(printf '%s ' "${files[@]##*/}")"
  else
    message="Collector status $(date -u +%F)"
  fi
  # A push can fail on a network blip: try three times, a few minutes apart.
  git commit -q -m "$message"
  for attempt in 1 2 3; do
    if git push -q origin HEAD:main; then
      break
    fi
    [[ $attempt -eq 3 ]] && { echo "Push failed three times; will try again next run." >&2; exit 1; }
    sleep $((attempt * 120))
    git fetch -q origin && git rebase -q origin/main
  done
fi

if [[ ${#files[@]} -eq 0 ]]; then
  echo "No finished days to upload; status updated."
  exit 0
fi

mkdir -p "$DATA/sent"
mv "${files[@]}" "$DATA/sent/"
# Keep 30 days of local copies.
find "$DATA/sent" -name 'counts-*.csv' -mtime +30 -delete
echo "Uploaded ${#files[@]} file(s)."
