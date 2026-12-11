#!/usr/bin/env bash
# Enterprise Agent Platform : installation sur un serveur Debian qui a déjà Caddy et PostgreSQL
# (cas du VPS IONOS de PlayTime). Idempotent : peut être relancé sans rien casser.
#
# Usage : sudo ./install-eap.sh agents.exemple.fr [port]
#   agents.exemple.fr : sous-domaine, dont l'enregistrement DNS (A) pointe déjà vers ce serveur
#   port              : port local de l'API (défaut 5090), jamais exposé sur Internet
set -euo pipefail
DOMAIN="${1:?Usage: $0 sous-domaine.exemple.fr [port]}"
PORT="${2:-5090}"
BASE=/srv/eap/app
ENV_FILE=/etc/eap/eap.env

echo "== Vérifications"
command -v caddy >/dev/null || { echo "Caddy absent : ce script suppose un serveur déjà équipé." >&2; exit 1; }
command -v psql >/dev/null || { echo "PostgreSQL absent." >&2; exit 1; }
if ss -ltn "sport = :${PORT}" | grep -q LISTEN && ! systemctl is-active --quiet eap-api; then
  echo "Le port ${PORT} est déjà utilisé par un autre service : relancez avec un autre port." >&2; exit 1
fi

echo "== Utilisateur système eap (exécute l'API, aucun shell)"
id eap &>/dev/null || useradd --system --home /var/lib/eap --shell /usr/sbin/nologin eap
install -d -m 755 "$BASE" "$BASE/releases"

echo "== Base PostgreSQL eap (registre de consommation)"
if ! sudo -u postgres psql -tAc "SELECT 1 FROM pg_roles WHERE rolname='eap'" | grep -q 1; then
  DB_PASSWORD=$(openssl rand -base64 32 | tr -d '/+=' | cut -c1-32)
  sudo -u postgres psql -q -c "CREATE ROLE eap LOGIN PASSWORD '${DB_PASSWORD}'"
  sudo -u postgres psql -q -c "CREATE DATABASE eap OWNER eap"
  # Sous-shell : la restriction de droits (umask) ne s'applique qu'à ce fichier, pas à la suite du script.
  ( umask 077; echo "Host=127.0.0.1;Port=5432;Database=eap;Username=eap;Password=${DB_PASSWORD}" > /root/eap-db.txt )
fi

echo "== Configuration (secrets, lisible par root uniquement)"
install -d -m 755 /etc/eap
if [ ! -f "$ENV_FILE" ]; then
  install -m 600 /dev/null "$ENV_FILE"
  cat >> "$ENV_FILE" <<CONF
# Enterprise Agent Platform : configuration du serveur. Fichier lu par systemd (eap-api.service).
# Après modification : sudo systemctl restart eap-api
ASPNETCORE_ENVIRONMENT=Production
FinOps__Ledger=Postgres
ConnectionStrings__Eap=$(cat /root/eap-db.txt)
Auth__Mode=Local
Auth__KeysPath=/var/lib/eap/keys

# Modèle utilisé par tous les agents. Ici : Qwen sur le serveur privé (joint par Tailscale).
# Pour garder le modèle de chaque fiche (Gemini…), videz ces deux lignes et renseignez les clés plus bas.
Platform__ProviderOverride=qwen-local
Platform__ModelOverride=qwen4-35b-a3b-iq4
# Recherche par mots-clés : la recherche hybride des fiches demande un service d'embeddings (clé Google).
Platform__RetrievalModeOverride=Keyword
#QWEN_API_URL=http://nom-du-pc.tailnet.ts.net:8765
#QWEN_API_KEY=
#GEMINI_API_KEY=
#ANTHROPIC_API_KEY=

# Comptes : ajoutés par « sudo eap-add-user <identifiant> [--admin] » (empreintes, jamais les mots de passe).
CONF
fi
chmod 600 "$ENV_FILE"

echo "== Commandes d'administration"
cat > /usr/local/bin/eap-deploy <<'DEPLOY'
#!/usr/bin/env bash
# Installe une version de l'API à partir d'une archive (produite par deploy/publish-ionos.ps1), puis vérifie /health.
# En cas d'échec : retour automatique à la version précédente.
set -euo pipefail
ARCHIVE="${1:?Usage: eap-deploy archive.tar.gz}"
BASE=/srv/eap/app
PORT=$(systemctl show eap-api -p Environment --value | grep -o 'ASPNETCORE_URLS=http://127.0.0.1:[0-9]*' | grep -o '[0-9]*$')
REL="$BASE/releases/$(date +%Y%m%d-%H%M%S)"
PREV=$(readlink -f "$BASE/current" 2>/dev/null || true)
switch_to() { ln -sfn "$1" "$BASE/current.tmp" && mv -Tf "$BASE/current.tmp" "$BASE/current"; }

mkdir -p "$REL"
tar -xzf "$ARCHIVE" -C "$REL"
chmod 755 "$REL/Eap.Api"
switch_to "$REL"
systemctl restart eap-api

for _ in $(seq 1 30); do
  if curl -fsS --max-time 3 "http://127.0.0.1:${PORT}/health" >/dev/null 2>&1; then
    echo "Déployé : $(basename "$REL")"
    ls -1dt "$BASE"/releases/*/ | tail -n +6 | xargs -r rm -rf   # 5 versions conservées
    exit 0
  fi
  sleep 2
done
echo "/health ne répond pas après redémarrage" >&2
journalctl -u eap-api -n 30 --no-pager >&2 || true
if [ -n "$PREV" ] && [ -d "$PREV" ]; then
  echo "Retour à la version précédente : $(basename "$PREV")" >&2
  switch_to "$PREV"; systemctl restart eap-api
fi
exit 1
DEPLOY
chmod 755 /usr/local/bin/eap-deploy

cat > /usr/local/bin/eap-add-user <<'ADDUSER'
#!/usr/bin/env bash
# Ajoute un compte (mode Local). Le mot de passe est demandé sans écho ; seule son empreinte est enregistrée.
#   eap-add-user identifiant [--admin] [--tokens N]    (--tokens : plafond de tokens par jour, compte partagé)
set -euo pipefail
USAGE="Usage: eap-add-user identifiant [--admin] [--tokens N]"
ID="${1:?$USAGE}"; shift
ADMIN=""; TOKENS=""
while [ $# -gt 0 ]; do
  case "$1" in
    --admin) ADMIN=1; shift ;;
    --tokens) TOKENS="${2:?$USAGE}"; shift 2 ;;
    *) echo "$USAGE" >&2; exit 2 ;;
  esac
done
[ -z "$TOKENS" ] || [[ "$TOKENS" =~ ^[1-9][0-9]*$ ]] || { echo "--tokens : nombre entier positif." >&2; exit 2; }
ENV_FILE=/etc/eap/eap.env
[[ "$ID" =~ ^[A-Za-z0-9._@-]{2,64}$ ]] || { echo "Identifiant invalide (lettres, chiffres, . _ @ -)." >&2; exit 2; }
grep -q "^Auth__Users__[0-9]*__Id=${ID}$" "$ENV_FILE" && { echo "Le compte ${ID} existe déjà." >&2; exit 2; }
read -rsp "Mot de passe pour ${ID} : " P1; echo
read -rsp "Confirmation : " P2; echo
[ "$P1" = "$P2" ] || { echo "Les deux saisies diffèrent." >&2; exit 2; }
[ ${#P1} -ge 12 ] || { echo "12 caractères au minimum." >&2; exit 2; }
HASH=$(printf '%s\n' "$P1" | /srv/eap/app/current/Eap.Api hash-password)
N=$(grep -c '^Auth__Users__[0-9]*__Id=' "$ENV_FILE" || true)
# Valeur entre apostrophes : l'empreinte contient des « $ », qui ne doivent pas être interprétés.
printf "Auth__Users__%s__Id=%s\nAuth__Users__%s__PasswordHash='%s'\n" "$N" "$ID" "$N" "$HASH" >> "$ENV_FILE"
[ -z "$TOKENS" ] || printf 'Auth__Users__%s__DailyTokenLimit=%s\n' "$N" "$TOKENS" >> "$ENV_FILE"
if [ -n "$ADMIN" ]; then
  A=$(grep -c '^Auth__Admins__[0-9]*=' "$ENV_FILE" || true)
  printf 'Auth__Admins__%s=%s\n' "$A" "$ID" >> "$ENV_FILE"
fi
systemctl restart eap-api
echo "Compte ${ID} ajouté$([ -n "$ADMIN" ] && echo ' (administrateur)')$([ -n "$TOKENS" ] && echo ", ${TOKENS} tokens par jour")."
ADDUSER
chmod 755 /usr/local/bin/eap-add-user

cat > /usr/local/bin/eap-user-tokens <<'USERTOKENS'
#!/usr/bin/env bash
# Fixe ou retire le plafond de tokens par jour d'un compte existant (mode Local).
#   eap-user-tokens identifiant N        plafond de N tokens par jour (entrée + sortie, tous agents)
#   eap-user-tokens identifiant aucun    plus de plafond
set -euo pipefail
USAGE="Usage: eap-user-tokens identifiant N|aucun"
ID="${1:?$USAGE}"; VALUE="${2:?$USAGE}"
ENV_FILE=/etc/eap/eap.env
[ "$VALUE" = "aucun" ] || [[ "$VALUE" =~ ^[1-9][0-9]*$ ]] || { echo "$USAGE" >&2; exit 2; }
LINE=$(grep "^Auth__Users__[0-9]*__Id=${ID}$" "$ENV_FILE" || true)
[ -n "$LINE" ] || { echo "Compte ${ID} introuvable." >&2; exit 2; }
N=$(printf '%s' "$LINE" | sed -E 's/^Auth__Users__([0-9]+)__Id=.*/\1/')
sed -i "/^Auth__Users__${N}__DailyTokenLimit=/d" "$ENV_FILE"
[ "$VALUE" = "aucun" ] || printf 'Auth__Users__%s__DailyTokenLimit=%s\n' "$N" "$VALUE" >> "$ENV_FILE"
systemctl restart eap-api
echo "Compte ${ID} : $([ "$VALUE" = "aucun" ] && echo 'plus de plafond de tokens' || echo "${VALUE} tokens par jour")."
USERTOKENS
chmod 755 /usr/local/bin/eap-user-tokens

echo "== Service systemd eap-api"
cat > /etc/systemd/system/eap-api.service <<UNIT
[Unit]
Description=Enterprise Agent Platform (API et page de démonstration)
After=network-online.target postgresql.service
Wants=network-online.target

[Service]
Type=simple
User=eap
Group=eap
WorkingDirectory=${BASE}/current
ExecStart=${BASE}/current/Eap.Api
EnvironmentFile=${ENV_FILE}
Environment=ASPNETCORE_URLS=http://127.0.0.1:${PORT}
Environment=Platform__AgentsPath=${BASE}/current/agents
Environment=DOTNET_NOLOGO=1
Environment=DOTNET_CLI_TELEMETRY_OPTOUT=1
Restart=always
RestartSec=5
KillSignal=SIGINT
TimeoutStopSec=20
SyslogIdentifier=eap-api
StateDirectory=eap
StateDirectoryMode=0700
# Durcissement : système de fichiers en lecture seule, sauf /var/lib/eap (clés des sessions)
NoNewPrivileges=true
ProtectSystem=strict
ProtectHome=true
PrivateTmp=true
PrivateDevices=true
ProtectKernelTunables=true
ProtectKernelModules=true
ProtectControlGroups=true
RestrictSUIDSGID=true

[Install]
WantedBy=multi-user.target
UNIT
chmod 644 /etc/systemd/system/eap-api.service
systemctl daemon-reload
systemctl enable eap-api

echo "== Caddy : site ${DOMAIN} (HTTPS Let's Encrypt automatique)"
install -d -m 755 /etc/caddy/sites
cat > /etc/caddy/sites/eap.caddy <<SITE
${DOMAIN} {
	encode zstd gzip
	header {
		Strict-Transport-Security "max-age=31536000; includeSubDomains"
		X-Content-Type-Options "nosniff"
		Referrer-Policy "strict-origin-when-cross-origin"
		-Server
	}
	reverse_proxy 127.0.0.1:${PORT}
	log {
		output file /var/log/caddy/eap.log {
			roll_size 10MiB
			roll_keep 5
		}
	}
}
SITE
chmod 644 /etc/caddy/sites/eap.caddy   # lisible par l'utilisateur caddy
# Le Caddyfile principal (celui de PlayTime) charge les sites du dossier ; la ligne n'est ajoutée qu'une fois.
grep -q '^import /etc/caddy/sites/\*.caddy' /etc/caddy/Caddyfile || printf '\nimport /etc/caddy/sites/*.caddy\n' >> /etc/caddy/Caddyfile
caddy validate --config /etc/caddy/Caddyfile --adapter caddyfile
chown -R caddy:caddy /var/log/caddy   # « caddy validate » lancé en root peut créer les journaux en root
systemctl reload caddy

echo
echo "OK. Étapes suivantes :"
echo "  1. Depuis le PC : .\\deploy\\publish-ionos.ps1   (envoie et démarre la première version)"
echo "  2. Sur le serveur : sudo eap-add-user <identifiant> --admin"
echo "  3. Renseigner QWEN_API_URL et QWEN_API_KEY dans ${ENV_FILE}, puis : sudo systemctl restart eap-api"
echo "  4. Ouvrir https://${DOMAIN}"
