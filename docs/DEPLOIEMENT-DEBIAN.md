# Déploiement sur un serveur Debian

Ce guide installe la plateforme sur un serveur Debian qui fait déjà tourner **Caddy** (HTTPS automatique) et
**PostgreSQL**, à côté d'autres sites. Il n'utilise aucun service Google : pour le déploiement Google Cloud Run,
voir [DEPLOIEMENT.md](DEPLOIEMENT.md).

## Ce qui change par rapport à Google Cloud

| Besoin | Google Cloud Run | Serveur Debian |
|---|---|---|
| Connexion des utilisateurs | IAP (compte Google), jeton vérifié par l'application | Comptes locaux : identifiant et mot de passe (empreinte PBKDF2), session par cookie |
| Registre de consommation (plafonds, tableau des coûts) | Firestore | PostgreSQL (table `usage_records`) |
| Traces | Cloud Trace | Destination OTLP au choix (Jaeger, Langfuse) via `OTEL_EXPORTER_OTLP_ENDPOINT`, sinon aucune |
| HTTPS | Fourni par Google | Caddy (certificat Let's Encrypt) |
| Secrets | Secret Manager | `/etc/eap/eap.env`, lisible par root seulement |

Le code est le même : le choix se fait par la configuration (`Auth__Mode`, `FinOps__Ledger`).

## Architecture sur le serveur

```
Internet ──HTTPS──▶ Caddy (sous-domaine) ──HTTP 127.0.0.1:5090──▶ eap-api (systemd, utilisateur eap)
                                                                    │
                                     PostgreSQL (base eap) ◀────────┤
                                                                    └──▶ fournisseur de modèle
                                                                         (Qwen privé via Tailscale, ou API Gemini, Claude…)
```

- L'API n'écoute que sur la boucle locale : seul Caddy est exposé.
- Le service tourne sous un utilisateur système sans shell, avec un système de fichiers en lecture seule
  (sauf `/var/lib/eap`, qui garde les clés de chiffrement des sessions).
- Les versions sont installées dans `/srv/eap/app/releases/`, la version active est le lien `/srv/eap/app/current`.
  Les 5 dernières sont gardées ; une version qui ne répond pas sur `/health` est remplacée par la précédente.

## Installation

### 1. Sous-domaine

Chez le gestionnaire du domaine, créer un enregistrement **A** pour le sous-domaine (par exemple `agents`)
vers l'adresse IP du serveur. Attendre qu'il réponde (`nslookup agents.exemple.fr`) : Caddy en a besoin pour
obtenir le certificat.

### 2. Préparation du serveur (une fois)

```powershell
scp deploy/debian/install-eap.sh utilisateur@serveur:/tmp/
ssh -t utilisateur@serveur "sudo install -m 700 /tmp/install-eap.sh /root/ && sudo /root/install-eap.sh agents.exemple.fr"
```

Le script est idempotent. Il crée l'utilisateur `eap`, la base PostgreSQL `eap` (mot de passe aléatoire, gardé dans
`/root/eap-db.txt`), le fichier de configuration, le service `eap-api` et le site Caddy. Il ajoute au `Caddyfile`
principal la ligne `import /etc/caddy/sites/*.caddy` si elle n'y est pas.

> Si un autre projet réécrit entièrement `/etc/caddy/Caddyfile`, cette ligne disparaît : relancer `install-eap.sh`
> la remet.

### 3. Première version

Depuis le poste de développement, à la racine du dépôt :

```powershell
$env:EAP_DEPLOY_SERVER = "utilisateur@serveur"
.\deploy\publish-ionos.ps1
```

Le script lance les tests, compile une version autonome pour Linux (aucun runtime .NET à installer sur le serveur),
y joint les fiches agents, l'envoie et l'active.

### 4. Comptes

```bash
sudo eap-add-user alice --admin    # administrateur : voit les coûts de tous les utilisateurs (chacun voit les siens)
sudo eap-add-user bob
sudo eap-add-user demo --tokens 50000   # compte partagé (identifiants publiés) : 50 000 tokens par jour au plus
sudo eap-user-tokens demo 80000         # changer le plafond d'un compte existant (« aucun » pour le retirer)
```

Le mot de passe est demandé sans écho (12 caractères au minimum) ; seule son empreinte est écrite dans
`/etc/eap/eap.env`.

Le plafond de tokens compte l'entrée et la sortie de toutes les questions du jour du compte, tous agents confondus
(remise à zéro à minuit UTC). Il est vérifié avant chaque question : la dernière question acceptée peut le dépasser
d'une réponse au plus. Une fois le plafond atteint, l'API répond 429 avec un message clair, et la page affiche le
quota restant. Il s'ajoute au quota de requêtes de chaque fiche agent (`max_requests_per_user_per_day`) et protège la
machine qui fait tourner le modèle, même quand celui-ci ne coûte rien.

Pour retirer un compte, supprimer ses lignes `Auth__Users__N__…` dans ce fichier puis
`sudo systemctl restart eap-api` : ses sessions ouvertes sont refusées dès la requête suivante.

### 5. Modèle

Par défaut, `install-eap.sh` configure tous les agents sur **Qwen hébergé sur un serveur privé** (`qwen-local`).
Renseigner dans `/etc/eap/eap.env` :

```
QWEN_API_URL=http://nom-du-serveur-qwen:8765
QWEN_API_KEY=...
```

Si le serveur Qwen est sur un réseau privé (domicile, bureau), le serveur Debian doit pouvoir le joindre, par exemple
en rejoignant le même réseau **Tailscale** (`curl -fsSL https://tailscale.com/install.sh | sh`, puis `sudo tailscale up`).
Le service ne répond alors que lorsque le serveur Qwen est allumé.

Pour utiliser les modèles déclarés dans chaque fiche (Gemini, Claude…), vider `Platform__ProviderOverride` et
`Platform__ModelOverride`, et renseigner les clés (`GEMINI_API_KEY`, `ANTHROPIC_API_KEY`).

Après toute modification : `sudo systemctl restart eap-api`.

## Vérifications

```bash
systemctl status eap-api                   # service actif
curl -s http://127.0.0.1:5090/health       # {"status":"ok","agents":2}
journalctl -u eap-api -n 50 --no-pager     # journaux
sudo -u postgres psql eap -c "SELECT day, agent_id, count(*), sum(cost_usd) FROM usage_records GROUP BY 1, 2 ORDER BY 1 DESC;"
```

Puis ouvrir `https://agents.exemple.fr` : la page demande de se connecter.

## Sécurité

- Mots de passe : PBKDF2-SHA256, 600 000 itérations, sel aléatoire. Un identifiant inconnu coûte le même calcul
  qu'un vrai (le temps de réponse ne révèle pas quels comptes existent).
- Au plus 10 tentatives de connexion par adresse IP et par 5 minutes.
- Cookie de session `HttpOnly`, `Secure`, `SameSite=Strict`. Une session dure 8 h sans activité et 12 h au maximum
  depuis la connexion ; elle est refusée si le compte est retiré ou si son mot de passe change.
- L'identifiant de l'utilisateur est haché avant d'être enregistré dans la table de consommation.
