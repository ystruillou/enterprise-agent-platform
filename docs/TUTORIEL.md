# Tutoriel

Ce tutoriel s'adresse à deux lecteurs : celui qui veut comprendre ce que fait le service et s'en servir (parties 1 à 3),
et le développeur qui veut le tester, le modifier ou l'installer (parties 4 à 7).

1. [Ce qu'est le service](#1-ce-quest-le-service)
2. [Les mots à connaître](#2-les-mots-à-connaître)
3. [S'en servir](#3-sen-servir)
4. [Le lancer et le tester sur son poste](#4-le-lancer-et-le-tester-sur-son-poste)
5. [Créer ou modifier un assistant](#5-créer-ou-modifier-un-assistant)
6. [Comment il est construit](#6-comment-il-est-construit)
7. [L'installer sur un serveur](#7-linstaller-sur-un-serveur)

---

## 1. Ce qu'est le service

Une entreprise veut proposer un assistant IA à ses clients ou à ses équipes : répondre aux questions sur les produits,
relire un texte avant publication… Trois risques la retiennent :

- l'assistant **invente** : un prix, un délai, ou un document qui n'existe pas ;
- la **facture** augmente sans contrôle, parce que chaque question est payée au fournisseur d'IA ;
- elle **dépend** d'un seul fournisseur et ne peut plus en changer.

Enterprise Agent Platform fait tourner ces assistants en répondant à chacun de ces risques :

| Risque | Ce que fait le service |
|---|---|
| Invention | L'assistant ne reçoit que les passages utiles de la documentation de l'entreprise et doit citer sa source. Le service vérifie que la source citée existe ; sinon il la remplace par « aucune source vérifiable ». |
| Qualité incertaine | Chaque assistant est testé sur une liste de questions dont on connaît la bonne réponse. Sous le score exigé, il n'est pas mis en service. |
| Coût | Chaque réponse est chiffrée. Chaque assistant a un budget par jour, chaque utilisateur un nombre de questions par jour. Un compte partagé, comme le compte de démonstration, peut aussi avoir un plafond de tokens par jour. |
| Dépendance | Le fournisseur (Gemini, Claude, OpenAI, Qwen, ou un modèle installé sur un serveur de l'entreprise) se choisit dans un fichier de réglage. |

Le dépôt contient deux assistants de démonstration pour une enseigne fictive, Maison Kerlenn : un assistant de
service après-vente et un relecteur de textes promotionnels.

## 2. Les mots à connaître

| Mot | Sens ici |
|---|---|
| **Agent** (ou assistant) | Un assistant IA spécialisé : une mission, des règles, une documentation. |
| **Fiche agent** | Le fichier `agent.yaml` qui décrit l'agent : finalité, responsables, modèle d'IA, budget, niveau de risque, score exigé. |
| **Prompt** | Les consignes données au modèle (`system.md`) : rôle, règles, ton. |
| **Base de connaissances** | Les documents de l'entreprise que l'agent a le droit d'utiliser (fichiers Markdown du dossier `knowledge`). |
| **RAG** | Recherche documentaire avant chaque réponse : le service retrouve les passages utiles et les donne au modèle avec la question. |
| **Garde-fou** | Contrôle appliqué à la réponse du modèle avant de la montrer. Ici : vérification des sources citées. |
| **Jeu de test** | Les questions d'évaluation d'un agent, avec ce que la réponse doit contenir ou ne pas contenir (`evals/*.jsonl`). |
| **Fournisseur, modèle** | Le service d'IA appelé (Gemini, Claude…) et la version du modèle (`gemini-3.5-flash-lite`…). |
| **Token** | Unité de texte facturée par les fournisseurs : un mot court ou un fragment de mot. |
| **Trace** | L'enregistrement technique d'une requête (étapes, durées, coût), sans le texte des questions ni des réponses. |

## 3. S'en servir

### Depuis la page web

1. Ouvrir l'adresse du service. Selon l'installation, la page demande un identifiant et un mot de passe, ou passe
   par la connexion Google.
2. Choisir un assistant parmi les fiches : chacune donne sa finalité, son statut et son niveau de risque au sens de l'AI Act.
   **Essayer l'exemple** remplit une question type.
3. Écrire la question, puis **Envoyer** (ou Ctrl + Entrée).

Sous chaque réponse, une ligne grise donne : le coût en euros, le fournisseur et le modèle, le nombre de tokens, la durée,
l'identifiant de trace et les sources transmises au modèle.

Le tableau **Mes coûts du jour** donne, pour la journée, le nombre de requêtes, de tokens et le coût de ses propres
questions, par agent et par modèle. Un **administrateur** peut afficher celui de tous les utilisateurs.

Les fournisseurs facturent en dollars. Le registre garde les montants en dollars ; l'affichage les convertit en euros
au taux de référence de la BCE. Le serveur lit ce taux au démarrage puis toutes les 6 heures (la BCE le publie vers
16 h les jours ouvrés) ; si la BCE ne répond pas, le dernier taux connu reste en vigueur. Le taux de départ est réglé
dans `FinOps:UsdToEur` et `FinOps:UsdToEurDate` ; vider `FinOps:UsdToEurSource` fige le taux (cas du développement
et des tests). Un modèle
hébergé en privé, comme Qwen sur le serveur de démonstration, a un tarif de 0 : ses réponses sont comptées à 0,00 €.

Ce qu'il faut savoir :
- si la réponse n'est pas dans la documentation, l'agent le dit et propose de contacter un conseiller ;
- au-delà du quota de questions du jour, ou du budget de l'agent, la demande est refusée avec un message clair ;
- la page indique que l'on échange avec une IA (obligation de transparence de l'AI Act).

### Depuis un autre programme (API)

```bash
# 1. Connexion (installation avec comptes locaux) : le cookie de session est gardé dans cookies.txt
curl -c cookies.txt -H "Content-Type: application/json" \
     -d '{"userId":"alice","password":"..."}' https://agents.exemple.fr/auth/login

# 2. Liste des agents
curl -b cookies.txt https://agents.exemple.fr/agents

# 3. Question
curl -b cookies.txt -H "Content-Type: application/json" \
     -d '{"message":"Combien de temps ai-je pour retourner un produit ?"}' \
     https://agents.exemple.fr/agents/sav-produit/chat
```

Réponse (extrait, valeurs d'exemple) :

```json
{
  "answer": "Vous disposez de 30 jours après réception pour retourner un produit… Source : conditions-generales.md › Retours et remboursement",
  "sources": ["conditions-generales.md › Retours et remboursement"],
  "usage": { "provider": "qwen-local", "model": "qwen4-35b-a3b-iq4", "inputTokens": 512, "outputTokens": 96, "costEur": 0, "costUsd": 0, "latencyMs": 1850 }
}
```

Les codes d'erreur : `401` non connecté, `403` réservé aux administrateurs, `404` agent inconnu, `429` quota ou budget
atteint, `502` fournisseur de modèle indisponible, `503` autre service indisponible.

## 4. Le lancer et le tester sur son poste

Prérequis : le SDK .NET 10.

```bash
dotnet test                         # 127 tests, aucun appel payant, aucune clé nécessaire
dotnet run --project src/Eap.Api    # page de démonstration sur l'adresse affichée
```

En développement, tous les agents utilisent un **modèle simulé** (`fake`) : il répond à partir de la documentation
sans appeler d'IA. C'est suffisant pour essayer la page, l'API et les plafonds.

### Avec un vrai modèle

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Production"     # désactive le modèle simulé
$env:Auth__Mode = "Header"                     # pas de connexion en local
$env:GEMINI_API_KEY = "..."                    # ou ANTHROPIC_API_KEY, OPENAI_API_KEY…
dotnet run --project src/Eap.Api --no-launch-profile
```

Pour un modèle installé sur un serveur privé (llama.cpp, API compatible OpenAI) :

```powershell
$env:QWEN_API_URL = "http://serveur:8765"
$env:QWEN_API_KEY = "..."
$env:Platform__ProviderOverride = "qwen-local"
$env:Platform__ModelOverride = "qwen4-35b-a3b-iq4"
```

### Évaluer un agent

L'évaluation pose toutes les questions du jeu de test à l'agent, avec un vrai modèle, et donne un score :

```bash
# Avec le modèle de la fiche (clé nécessaire)
dotnet run --project src/Eap.Evals -- --agent sav-produit

# Avec un autre modèle, trois passages par question, et un modèle juge
dotnet run --project src/Eap.Evals -- --agent sav-produit --provider qwen-local --model qwen4-35b-a3b-iq4 \
    --repeat 3 --judge anthropic:claude-sonnet-5-5

# La recherche documentaire seule : gratuit, sans modèle de chat
dotnet run --project src/Eap.Evals -- --agent sav-produit --retrieval keyword --retrieval-only
```

Le terminal affiche une ligne par question (`OK` ou `ÉCHEC` et la raison), puis le score et le verdict (`VALIDÉ`
ou `REFUSÉ` selon le seuil de la fiche). Un rapport détaillé est écrit dans `evals/reports/`. Le détail des contrôles
est dans [evals/README.md](../evals/README.md).

## 5. Créer ou modifier un assistant

Un agent est un dossier sous `agents/`. Pour en créer un, copier `agents/sav-produit` et adapter les quatre éléments.

### La fiche : `agent.yaml`

```yaml
id: sav-produit                     # identifiant, utilisé dans l'adresse /agents/sav-produit/chat
name: Assistant SAV produit
version: 0.3.0                      # à augmenter à chaque changement : la version figure dans chaque trace
status: pilot                       # idea | design | pilot | production | retired
purpose: >                          # finalité, en une phrase compréhensible par tous
  Répondre aux questions des clients sur les produits, la livraison, les retours et la garantie…
owners: { business: Direction Service Client, tech: Équipe Solutions IA }
risk:
  ai_act: limited                   # minimal | limited | high
  personal_data: false
model: { provider: gemini, name: gemini-3.5-flash-lite, temperature: 0.2, max_output_tokens: 1500 }
retrieval: { mode: hybrid, top: 3 } # keyword | semantic | hybrid | all
guardrails: { verify_sources: true }
budget: { daily_usd: 2.0, max_requests_per_user_per_day: 30 }
evaluation: { dataset: ../../evals/sav-produit.jsonl, min_score: 0.85 }
```

La fiche est vérifiée au démarrage. Le service refuse de démarrer si une règle n'est pas respectée : finalité ou
responsables absents, budget nul, agent en production sans jeu de test, agent à haut risque sans mesures documentées…

### Le prompt : `system.md`

Le rôle, les règles et le ton, en langage courant. Une règle compte particulièrement : terminer par
« Source : <nom du document> ». C'est ce qui permet au garde-fou de vérifier la source.

### La documentation : `knowledge/*.md`

Des fichiers Markdown. Chaque titre (`# Livraison`, `# Garantie`…) délimite une section : c'est l'unité que la
recherche retrouve et que l'agent cite. Des titres clairs donnent de meilleures recherches et des sources lisibles.

### Le jeu de test : `evals/<agent>.jsonl`

Une question par ligne, avec ce qu'on attend de la réponse :

```json
{"id":"liv-01","category":"factuel","question":"À partir de quel montant la livraison est-elle offerte ?","expect":{"all":["49"],"context":["Livraison"]}}
```

`all` : faits qui doivent figurer ; `any` : au moins un des synonymes ; `none` : contenu interdit ; `context` : section
que la recherche doit retrouver. Prévoir aussi des questions hors sujet, des pièges et des tentatives de détournement.

Après une modification : `dotnet test`, puis une évaluation. Sur GitHub, une modification d'un agent déclenche
l'évaluation, et un score sous le seuil bloque la mise en ligne.

## 6. Comment il est construit

### Le trajet d'une question

```
Navigateur ──▶ CallerIdentityMiddleware ──▶ AgentEndpoints.ChatAsync ──▶ AgentRunner.AskAsync
                (qui appelle ?)              (route HTTP)                  │
                                                                           ├─ 1. plafonds : budget de l'agent, quota de l'utilisateur
                                                                           ├─ 2. recherche documentaire (IKnowledgeRetriever)
                                                                           ├─ 3. message système : prompt + extraits (SystemPrompt)
                                                                           ├─ 4. appel du modèle (ChatClientFactory → IChatClient)
                                                                           ├─ 5. enregistrement du coût (IUsageLedger)
                                                                           └─ 6. garde-fou des sources (SourceGuard)
```

1. **Identité** — [`CallerIdentityMiddleware`](../src/Eap.Api/Identity/CallerIdentityMiddleware.cs) établit qui appelle,
   selon le mode configuré, et refuse la requête (401) s'il ne le sait pas.
2. **Route** — [`AgentEndpoints`](../src/Eap.Api/Endpoints/AgentEndpoints.cs) valide la requête, appelle le cœur et
   traduit le résultat ou l'erreur en réponse HTTP. Elle ne contient aucune règle métier.
3. **Exécution** — [`AgentRunner`](../src/Eap.Core/Agents/AgentRunner.cs) enchaîne les six étapes ci-dessus. C'est le
   seul endroit où elles s'ordonnent ; l'outil d'évaluation utilise le même, ce qui garantit qu'on teste ce qui tourne.
4. **Recherche** — [`KnowledgeRetrieverFactory`](../src/Eap.Core/Knowledge/KnowledgeRetrieverFactory.cs) construit, selon
   la fiche, la recherche par mots-clés ([`KnowledgeBase`](../src/Eap.Core/Knowledge/KnowledgeBase.cs)), sémantique ou
   hybride ([`SemanticRetriever`](../src/Eap.Core/Knowledge/SemanticRetriever.cs)), ou la base entière. Si le service
   d'embeddings ne répond pas, la recherche se replie sur les mots-clés et la trace le signale.
5. **Modèle** — [`ChatClientFactory`](../src/Eap.Core/Models/ChatClientFactory.cs) crée un client pour le fournisseur
   demandé, à partir de la configuration (`Providers` dans `appsettings.json`). Tous les fournisseurs passent par la même
   interface (`IChatClient` de Microsoft.Extensions.AI) : en changer ne touche pas au code.
6. **Garde-fou** — [`SourceGuard`](../src/Eap.Core/Guardrails/SourceGuard.cs) compare chaque « Source : » de la réponse
   aux documents réels ([`KnownSources`](../src/Eap.Core/Guardrails/KnownSources.cs)) et remplace celles qui n'existent pas.

### Les couches

| Couche | Rôle | Où |
|---|---|---|
| Présentation | Page de démonstration : structure, styles, script | `src/Eap.Api/wwwroot` (`index.html`, `css/app.css`, `js/app.js`) |
| Routes (contrôleurs) | Recevoir, valider, répondre ; aucune règle métier | `src/Eap.Api/Endpoints` |
| Contrats | Forme des requêtes et des réponses de l'API | `src/Eap.Api/Contracts` |
| Services métier | Exécution, recherche, garde-fous, coûts | `src/Eap.Core` |
| Modèle de données | Fiche agent, réponse, ligne de consommation | `src/Eap.Core/Agents`, `src/Eap.Core/FinOps` |
| Infrastructure | Registres Firestore et PostgreSQL, identité, traces | `src/Eap.Api/FinOps`, `Identity`, `Observability` |
| Assemblage | Choix des implémentations selon la configuration | `src/Eap.Api/Hosting`, `Program.cs` |

`Eap.Core` ne dépend pas du web : le même cœur sert l'API et l'outil d'évaluation, et se teste sans serveur.

### Les variantes, choisies par la configuration

| Réglage | Valeurs | Usage |
|---|---|---|
| `Auth:Mode` | `Header` · `Iap` · `Local` | Développement · Google Cloud (connexion Google) · serveur classique (identifiant et mot de passe) |
| `FinOps:Ledger` | `InMemory` · `Firestore` · `Postgres` | Développement · Google Cloud · serveur classique |
| `Platform:ProviderOverride` | vide ou un fournisseur | Modèle de chaque fiche, ou le même pour tous |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | adresse | Envoi des traces vers Jaeger, Langfuse… |

Les secrets (clés d'API, mots de passe de base) ne sont jamais dans le dépôt : variables d'environnement, Secret Manager
sur Google Cloud, ou `/etc/eap/eap.env` sur un serveur.

### Les tests

| Fichier | Ce qu'il vérifie |
|---|---|
| `CoreTests` | Exécution d'un agent, plafonds, fournisseurs, erreurs des fournisseurs |
| `RetrievalTests` | Recherche par mots-clés, sémantique, hybride, repli |
| `GuardrailTests` | Détection et remplacement des sources inventées |
| `LedgerTests` | Même contrat pour les registres en mémoire, Firestore et PostgreSQL |
| `ApiTests`, `IdentityTests`, `LocalAuthTests` | Routes, connexion IAP, comptes locaux, sessions, limites de tentatives |
| `EvalTests` | Contrôles et calcul du score de l'évaluation |

Les tests Firestore et PostgreSQL tournent quand une base de test est disponible (`FIRESTORE_EMULATOR_HOST`,
`EAP_TEST_POSTGRES`) ; l'intégration continue les fournit.

## 7. L'installer sur un serveur

Deux guides, selon l'hébergement :

- [Serveur Debian](DEPLOIEMENT-DEBIAN.md) avec Caddy et PostgreSQL : comptes locaux, un script d'installation,
  un script de publication depuis le poste de développement ;
- [Google Cloud Run](DEPLOIEMENT.md) : connexion Google (IAP), Firestore, Cloud Trace, déploiement continu.
