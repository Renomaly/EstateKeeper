#!/usr/bin/env bash
# Sets up (or updates) the EstateKeeper collector on a fresh Ubuntu 24.04 or Oracle Linux 9 server. Run as root: sudo bash setup.sh
# Safe to run again: it pulls the latest source, rebuilds, and restarts. Pass --tokens to replace the saved tokens.
set -euo pipefail

SOURCE_REPO="Renomaly/EstateKeeper"
DATA_REPO="Renomaly/EstateKeeper-Data"
SVC_USER="estatekeeper"
HOME_DIR="/var/lib/estatekeeper"
OPT="/opt/estatekeeper"
GIT_NAME="Renomaly"
GIT_EMAIL="216412033+Renomaly@users.noreply.github.com"

[[ $EUID -eq 0 ]] || { echo "Run this as root: sudo bash setup.sh" >&2; exit 1; }
cd /  # the service account can't read /root, which made dotnet-install print harmless "find" warnings

# Small servers run out of memory installing packages and building .NET; add 2 GB of swap if there is less than 2 GB of RAM and no swap.
if [[ $(awk '/MemTotal/ {print $2}' /proc/meminfo) -lt 2000000 && $(swapon --show | wc -l) -eq 0 ]]; then
  echo "==> Adding 2 GB swap"
  dd if=/dev/zero of=/swapfile bs=1M count=2048 status=none && chmod 600 /swapfile && mkswap /swapfile >/dev/null && swapon /swapfile
  grep -q '^/swapfile' /etc/fstab || echo '/swapfile none swap sw 0 0' >> /etc/fstab
fi

echo "==> Installing packages"
if command -v apt-get >/dev/null; then
  export DEBIAN_FRONTEND=noninteractive
  apt-get update -qq
  apt-get install -y -qq git curl ca-certificates gzip sudo >/dev/null
  # Security updates install themselves daily. When one needs a reboot, it happens at 16:30 UTC: just after the
  # collector's own 16:00 reconnect and far from the lottery's 14:59 UTC boundary. The collector starts again by itself.
  apt-get install -y -qq unattended-upgrades >/dev/null
  cat > /etc/apt/apt.conf.d/20auto-upgrades <<'APT'
APT::Periodic::Update-Package-Lists "1";
APT::Periodic::Unattended-Upgrade "1";
APT
  cat > /etc/apt/apt.conf.d/52estatekeeper-upgrades <<'APT'
Unattended-Upgrade::Automatic-Reboot "true";
Unattended-Upgrade::Automatic-Reboot-Time "16:30";
APT
  timedatectl set-timezone UTC 2>/dev/null || true
elif command -v dnf >/dev/null; then
  # Oracle Linux / RHEL family (Oracle Cloud's default image).
  dnf install -y -q git curl ca-certificates gzip sudo tar findutils >/dev/null
else
  echo "Unsupported system: needs Ubuntu/Debian (apt) or Oracle Linux/RHEL (dnf)." >&2; exit 1
fi

echo "==> Creating the service account"
id "$SVC_USER" >/dev/null 2>&1 || useradd --system --home-dir "$HOME_DIR" --create-home --shell /usr/sbin/nologin "$SVC_USER"
mkdir -p "$OPT" "$HOME_DIR/data"
chown "$SVC_USER:$SVC_USER" "$OPT" "$HOME_DIR" "$HOME_DIR/data"
as_svc() { sudo -u "$SVC_USER" -H env HOME="$HOME_DIR" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 "$@"; }

CREDS="$HOME_DIR/.git-credentials"
if [[ ! -s $CREDS || ${1:-} == "--tokens" ]]; then
  echo "==> GitHub tokens (typing is hidden)"
  read -rsp "  Read-only token for $SOURCE_REPO: " READ_TOKEN; echo
  read -rsp "  Read and write token for $DATA_REPO: " DATA_TOKEN; echo
  [[ -n $READ_TOKEN && -n $DATA_TOKEN ]] || { echo "Both tokens are needed." >&2; exit 1; }
  umask 077
  printf 'https://x-access-token:%s@github.com/%s.git\nhttps://x-access-token:%s@github.com/%s.git\n' \
    "$READ_TOKEN" "$SOURCE_REPO" "$DATA_TOKEN" "$DATA_REPO" > "$CREDS"
  umask 022
  unset READ_TOKEN DATA_TOKEN
  chown "$SVC_USER:$SVC_USER" "$CREDS"
  chmod 600 "$CREDS"
fi
as_svc git config --global credential.helper store
as_svc git config --global credential.useHttpPath true
as_svc git config --global user.name "$GIT_NAME"
as_svc git config --global user.email "$GIT_EMAIL"
as_svc git config --global init.defaultBranch main

echo "==> Getting the source"
if [[ -d $OPT/src/.git ]]; then
  as_svc git -C "$OPT/src" fetch -q origin main
  as_svc git -C "$OPT/src" reset -q --hard origin/main
else
  as_svc git clone -q "https://github.com/$SOURCE_REPO.git" "$OPT/src"
fi
as_svc git -C "$OPT/src" submodule --quiet update --init

echo "==> Getting the data repo"
if [[ ! -d $HOME_DIR/data-repo/.git ]]; then
  as_svc git clone -q "https://github.com/$DATA_REPO.git" "$HOME_DIR/data-repo"
fi

echo "==> Installing .NET 10"
if [[ ! -x $OPT/dotnet/dotnet ]] || ! "$OPT/dotnet/dotnet" --list-sdks | grep -q '^10\.'; then
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
  as_svc bash /tmp/dotnet-install.sh --channel 10.0 --install-dir "$OPT/dotnet" >/dev/null
  rm -f /tmp/dotnet-install.sh
fi

echo "==> Building the collector"
as_svc "$OPT/dotnet/dotnet" publish "$OPT/src/src/EstateKeeper.Collector" -c Release -o "$OPT/app.new" -v quiet
rm -rf "$OPT/app" && mv "$OPT/app.new" "$OPT/app"
install -m 755 "$OPT/src/collector/push-data.sh" /usr/local/bin/estatekeeper-push-data

echo "==> Installing services"
cat > /etc/systemd/system/estatekeeper-collector.service <<UNIT
[Unit]
Description=EstateKeeper collector (PaissaDB lottery entry counts)
Wants=network-online.target
After=network-online.target

[Service]
User=$SVC_USER
Environment=DOTNET_ROOT=$OPT/dotnet
Environment=DOTNET_CLI_TELEMETRY_OPTOUT=1
ExecStart=$OPT/dotnet/dotnet $OPT/app/EstateKeeper.Collector.dll $HOME_DIR/data
Restart=always
RestartSec=60
NoNewPrivileges=true
ProtectSystem=strict
ProtectHome=true
PrivateTmp=true
ReadWritePaths=$HOME_DIR

[Install]
WantedBy=multi-user.target
UNIT

cat > /etc/systemd/system/estatekeeper-push.service <<UNIT
[Unit]
Description=Upload finished EstateKeeper count files to $DATA_REPO
Wants=network-online.target
After=network-online.target

[Service]
Type=oneshot
User=$SVC_USER
Environment=HOME=$HOME_DIR
ExecStart=/usr/local/bin/estatekeeper-push-data $HOME_DIR/data $HOME_DIR/data-repo
NoNewPrivileges=true
ProtectSystem=strict
ProtectHome=true
PrivateTmp=true
ReadWritePaths=$HOME_DIR
UNIT

cat > /etc/systemd/system/estatekeeper-push.timer <<UNIT
[Unit]
Description=Upload EstateKeeper count files daily

[Timer]
OnCalendar=*-*-* 00:20:00 UTC
RandomizedDelaySec=10m
Persistent=true

[Install]
WantedBy=timers.target
UNIT

systemctl daemon-reload
systemctl enable --now estatekeeper-push.timer >/dev/null
systemctl enable estatekeeper-collector.service >/dev/null
systemctl restart estatekeeper-collector.service

sleep 5
echo
systemctl --no-pager --lines=5 status estatekeeper-collector.service || true
echo
echo "Done. The collector is running and uploads finished days at about 00:20 UTC."
echo "Watch it live:   sudo journalctl -u estatekeeper-collector -f"
echo "Upload now:      sudo systemctl start estatekeeper-push"
