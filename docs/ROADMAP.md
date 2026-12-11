# Avancement

Objectif du projet : réunir dans un seul dépôt ce qu'il faut pour mettre des assistants IA en service dans une
entreprise, avec des réponses vérifiées, des coûts plafonnés et un choix libre du fournisseur de modèle.

## Ce qui est fait

**Socle**
- Solution .NET 10 : API, cœur métier, outil d'évaluation, tests (aucun appel payant).
- Fiches agents en YAML, validées au chargement (règles de gouvernance minimales).
- Fournisseurs de modèles : Gemini, Claude, OpenAI, Qwen (API compatibles OpenAI), Qwen sur un serveur privé, et un modèle simulé pour les tests.
- Coûts : calcul à chaque appel, plafond quotidien par agent, quota par utilisateur.
- Traçabilité OpenTelemetry (conventions `gen_ai.*`), sans contenu sensible.

**Qualité des réponses**
- Jeux de test : 22 cas pour l'agent SAV (7 catégories), 20 cas pour le relecteur de conformité (8 catégories).
- Contrôles automatiques : faits attendus, formulations interdites, escalade, sources réelles, longueur, réponse complète.
- Modèle juge facultatif, rapport Markdown, code de sortie selon le seuil : la CI bloque une modification sous le seuil.
- Recherche documentaire par mots-clés, sémantique, hybride (fusion RRF) ou base entière, mesurée sur le jeu de test.
- Garde-fou de sortie : les sources citées sont vérifiées (Gemini passe de 82 % à 100 % sur l'agent SAV, 3 passages).
- Campagnes répétées (`--repeat 3`) : le résultat publié est celui des 3 passages.

**Déploiement**
- Google Cloud : Cloud Run à Paris, accès par IAP (jeton vérifié par l'application), Secret Manager, Cloud Trace,
  registre de consommation Firestore, déploiement continu sans clé (Workload Identity Federation). Voir [DEPLOIEMENT.md](DEPLOIEMENT.md).
- Serveur Debian (hors Google) : comptes locaux avec mot de passe, registre de consommation PostgreSQL, Caddy et systemd.
  Voir [DEPLOIEMENT-DEBIAN.md](DEPLOIEMENT-DEBIAN.md).

## Pistes

- Base vectorielle persistante (pgvector) quand la base de connaissances dépassera quelques centaines de sections.
- Grille d'évaluation fixe pour le juge, indépendante du prompt de l'agent, pour comparer deux versions d'un prompt.
- Garde-fou de pertinence : une source réelle mais hors sujet passe aujourd'hui le contrôle d'existence.
- Juge moins cher pour la CI, calibré contre un juge plus puissant sur les mêmes réponses.
- Service d'embeddings sur le serveur privé, pour la recherche hybride sans fournisseur externe.
- Claude par son SDK officiel (réglage de l'effort de raisonnement) au lieu de la couche compatible OpenAI.
- Journaux structurés corrélés aux traces.
- Kit de gouvernance : cycle de vie d'un agent, RACI, grille de classification AI Act, check-list RGPD.
