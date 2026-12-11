# Enterprise Agent Platform

Un programme qui fait fonctionner des assistants IA dans une entreprise, en contrôlant ce qu'ils répondent
et ce qu'ils coûtent.

> Projet personnel, construit sur un cas fictif : l'enseigne de grande distribution « Maison Kerlenn ».

## En bref

### Le problème

Une entreprise veut mettre un assistant IA à disposition de ses clients ou de ses équipes. Elle craint trois choses :

- l'assistant **invente** une réponse, ou cite un document qui n'existe pas ;
- la **facture** de l'IA augmente sans contrôle ;
- elle **dépend** d'un seul fournisseur d'IA et ne peut plus en changer.

### Ce que fait le programme

- **Il répond à partir des documents de l'entreprise**, et seulement d'eux. Avant chaque réponse, il cherche
  les passages utiles dans la documentation et les donne à l'IA.
- **Il vérifie les sources citées.** Si l'IA cite un document qui n'existe pas, le programme remplace
  la citation par « aucune source vérifiable » avant que l'utilisateur ne la voie.
- **Il plafonne les dépenses** : un budget par jour pour chaque assistant, un nombre de questions par jour
  pour chaque utilisateur, et au besoin un nombre de tokens par jour pour un compte (compte de démonstration). Le coût de chaque réponse est enregistré.
- **Il teste chaque assistant avant sa mise en service** sur une liste de questions dont on connaît la
  bonne réponse. Sous le score exigé, l'assistant n'est pas mis en ligne.
- **Il laisse le choix de l'IA** (Gemini, Claude, OpenAI ou Qwen). Changer de fournisseur se fait dans un
  fichier de réglage, sans toucher au code. L'IA peut aussi être installée sur un serveur de l'entreprise :
  aucune donnée ne sort alors de chez elle, et les réponses ne coûtent rien à l'usage.

### Un exemple

L'assistant du service après-vente reçoit cette question d'un client :

> Combien de temps ai-je pour retourner un produit ?

Il retrouve la section « Retours et remboursement » des conditions générales et répond dans ce sens :

> Vous disposez de 30 jours après réception pour retourner un produit, complet et dans son emballage
> d'origine. Le retour en magasin est gratuit.
> Source : conditions-generales.md › Retours et remboursement

Si la réponse n'est pas dans la documentation, il le dit et propose de passer la main à un conseiller.

### Les deux assistants de démonstration

| Assistant | Pour qui | Rôle |
|---|---|---|
| SAV produit | Clients | Répond sur les produits, la livraison, les retours et la garantie |
| Relecteur de conformité | Équipe marketing | Relit un texte promotionnel, signale les mentions manquantes et les formulations à risque. La décision reste humaine |

Chaque assistant est décrit dans une **fiche** lisible sans connaissance technique
([exemple](agents/sav-produit/agent.yaml)) : sa finalité, ses responsables, l'IA utilisée, son budget,
son niveau de risque au sens du règlement européen sur l'IA (AI Act) et le score exigé avant mise en service.

## Pour les développeurs

### Exigences et mise en œuvre

| Exigence d'entreprise | Mise en œuvre |
|---|---|
| **Indépendance vis-à-vis du fournisseur** | Abstraction `Microsoft.Extensions.AI` ; le modèle se choisit dans la fiche agent (`gemini`, `anthropic`, `openai`, `qwen`, ou `qwen-local` pour un modèle hébergé sur un serveur privé) |
| **Gouvernance** | Chaque agent a une **fiche** versionnée (`agents/*/agent.yaml`) : finalité, responsables, statut de cycle de vie, risque AI Act, données personnelles, budget, seuil d'évaluation. Elle est validée au démarrage |
| **Traçabilité** | OpenTelemetry (conventions `gen_ai.*`), export OTLP vers Langfuse, Cloud Trace ou Jaeger. Le contenu des prompts n'est **pas** journalisé par défaut (RGPD) |
| **FinOps** | Coût calculé à chaque appel, agrégé par agent et par modèle, plafond quotidien par agent et quota par utilisateur |
| **RAG** | Recherche par mots-clés, sémantique, hybride (fusion RRF) ou base entière (référentiel court à appliquer en totalité), choisie dans la fiche ; seuil de similarité calibré ; repli automatique sur les mots-clés si les embeddings sont indisponibles |
| **Garde-fous** | Vérification des sources citées avant de répondre : une source absente de la base est remplacée, l'intervention est tracée |
| **Qualité** | [Cadre d'évaluation](evals/README.md) : jeux de test, contrôles déterministes (dont la détection des **sources inventées**), modèle juge, seuil de passage en production inscrit dans la fiche et appliqué en CI |
| **Qualité** (suite) | Modèle juge en **arbitre** des contrôles par mots-clés ambigus, et en second regard sur toutes les réponses |
| **Sécurité** | Aucune clé dans le code : Secret Manager ou fichier de configuration du serveur, variables d'environnement en local ; validation des entrées ; identité vérifiée sur chaque route de données |
| **Déploiement** | Au choix : [Google Cloud Run à Paris](docs/DEPLOIEMENT.md) (connexion Google par IAP, registre Firestore) ou [serveur Debian](docs/DEPLOIEMENT-DEBIAN.md) (comptes locaux, registre PostgreSQL, Caddy, systemd) |

### Résultats d'évaluation de l'agent SAV

22 cas de test, seuil de passage en production à 85 % (détails et enseignements dans [docs/JOURNAL.md](docs/JOURNAL.md)).

**Comparaison de modèles** (recherche par mots-clés, 1 passage) :

| | `gemini-3.5-flash-lite` | `claude-haiku-5-5` |
|---|---|---|
| Score | 77 %, ❌ refusé | 86 %, ✅ validé |
| Sources inventées | 3 | 0 |
| Latence médiane | 0,6 s | 1,7 s |
| Coût des 22 cas | 0,0068 $ | 0,0048 $ |

**Amélioration mesurée étape par étape** (Gemini, même prompt, mêmes cas, 3 passages sauf mention) :

| Étape | Réponses factuelles justes | Sources inventées visibles | Score |
|---|---|---|---|
| Recherche par mots-clés (1 passage) | 14/16 | 3 | 77 % ❌ |
| + recherche hybride (embeddings + mots-clés) | 48/48 | 12 | 82 % ❌ |
| + garde-fou de sortie sur les sources | 48/48 | 0 (9 corrigées) | **100 %** ✅ |

**Comparaison finale** (recherche hybride + garde-fou, 3 passages) : Gemini 100 %, 0,6 s ; Claude Haiku 98 %, 2,0 s,
et seulement 2 interventions du garde-fou, inoffensives, contre 9 vraies inventions corrigées chez Gemini.

**Modèle hébergé sur un serveur privé** (11/12/2026) : Qwen 35B-A3B quantifié (`qwen4-35b-a3b-iq4`), servi par
llama.cpp sur un PC personnel, joint par le fournisseur `qwen-local`. Recherche par mots-clés, garde-fou
actif, 3 passages : **89 %** ✅ (59/66), 5 sources inventées corrigées par le garde-fou, latence médiane 1,9 s,
coût nul à l'usage. Les échecs viennent surtout de la recherche par mots-clés (sections attendues retrouvées : 39/48) ;
la recherche hybride demande un service d'embeddings, que ce serveur ne fournit pas encore.

### Architecture

```
            ┌──────────────────── Eap.Api (ASP.NET Core, .NET 10) ────────────────────┐
 Client ──▶ │ Identité (en-tête · IAP · comptes locaux)                               │
            │ Routes : /agents  /agents/{id}/chat  /finops/usage  /me  /auth  /health  │
            └──────────┬──────────────────────────────────────────────────────────────┘
                       ▼
            AgentRunner : plafonds → recherche documentaire (RAG) → appel modèle → garde-fous → registre de consommation
                       │                                               │                      │
                       ▼                                               ▼                      ▼
            ChatClientFactory ── IChatClient instrumenté ──▶ Gemini · Claude · GPT · Qwen · Qwen privé · fake
                       │                                                         mémoire · Firestore · PostgreSQL
                       └──▶ OpenTelemetry ──▶ OTLP (Cloud Trace, Jaeger, Langfuse)
```

| Dossier | Rôle |
|---|---|
| `agents/` | Fiches agents, prompts et bases de connaissances (le métier peut les relire dans Git) |
| `src/Eap.Core` | Cœur métier, sans dépendance au web : `Agents` (fiche, registre, exécution, message système), `Knowledge` (recherche), `Guardrails` (garde-fous), `FinOps` (consommation), `Models` (fournisseurs), `Text` (normalisation) |
| `src/Eap.Api` | API HTTP : `Endpoints` (routes), `Contracts` (requêtes et réponses), `Identity` (connexion), `Hosting` (assemblage au démarrage), `FinOps` (registres Firestore et PostgreSQL), `Observability` (export des traces), `wwwroot` (page de démonstration) |
| `src/Eap.Evals` | Outil d'évaluation : campagne, contrôles, modèle juge, rapports |
| `tests/` | Tests unitaires et d'intégration, sans clé API grâce au modèle simulé `fake` |
| `deploy/` | Installation et publication sur un serveur Debian |

Le [tutoriel](docs/TUTORIEL.md) explique le fonctionnement pas à pas.

### Démarrer en local

Prérequis : SDK .NET 10.

```bash
dotnet test                          # 136 tests, aucun appel payant
dotnet run --project src/Eap.Api     # http://localhost:5xxx
```

En environnement `Development`, tous les agents utilisent le modèle simulé (`Platform:ProviderOverride = fake`).
Pour appeler les vrais modèles, videz ce paramètre et définissez les clés voulues :

```powershell
$env:GEMINI_API_KEY = "..."          # https://aistudio.google.com/apikey
$env:ANTHROPIC_API_KEY = "..."
$env:ASPNETCORE_ENVIRONMENT = "Production"   # désactive le modèle simulé de appsettings.Development.json
$env:Auth__Mode = "Header"                   # en local : identité déclarée par la page, sans connexion
dotnet run --project src/Eap.Api --no-launch-profile
```

Pour comparer les fournisseurs sur un même agent, forcez-en un :
`$env:Platform__ProviderOverride = "qwen"; $env:Platform__ModelOverride = "qwen-plus"`.

### API

| Méthode | Route | Rôle |
|---|---|---|
| GET | `/agents` | Registre des agents (sans les prompts) |
| POST | `/agents/{id}/chat` | `{ "message": "..." }` → réponse, sources, trace, tokens, coût |
| GET | `/finops/usage?day=AAAA-MM-JJ&scope=me\|all` | Consommation du jour, en euros (taux BCE du jour) et en dollars : la sienne (`me`) ; celle de tous (`all`, administrateurs) |
| GET | `/me` | Utilisateur connecté |
| POST | `/auth/login`, `/auth/logout` | Connexion par identifiant et mot de passe (mode `Local` seulement) |
| GET | `/health` | Sonde de disponibilité (ouverte) |

Toutes les routes sauf `/health`, `/auth` et la page de démonstration exigent une identité : jeton IAP (Google Cloud),
cookie de session (comptes locaux), ou en-tête `X-User-Id` en développement.

### Documentation

- [docs/TUTORIEL.md](docs/TUTORIEL.md) : comprendre le service, s'en servir, le tester, son architecture
- [docs/ROADMAP.md](docs/ROADMAP.md) : ce qui est fait et les pistes
- [docs/DEPLOIEMENT.md](docs/DEPLOIEMENT.md) : déploiement Google Cloud, choix de sécurité et commandes
- [docs/DEPLOIEMENT-DEBIAN.md](docs/DEPLOIEMENT-DEBIAN.md) : déploiement sur un serveur Debian (Caddy, PostgreSQL)
- [docs/JOURNAL.md](docs/JOURNAL.md) : constats terrain (modèles retirés, alias qui dérivent, différences entre couches compatibles OpenAI…)

## Licence

MIT
