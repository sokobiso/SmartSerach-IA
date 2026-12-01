# Déploiement Railway

Créer un projet Railway vide, puis quatre services reliés au même dépôt GitHub. Garder une seule réplique par service.

Ne pas utiliser l'ancien champ **Config-as-code** : Railway l'a déprécié pour les nouveaux services. Laisser ce champ vide. Chaque service sélectionne son Dockerfile avec la variable `RAILWAY_DOCKERFILE_PATH`.

## 1. Service `smartsearch-api`

Ajouter les variables :

```text
PORT=8080
RAILWAY_DOCKERFILE_PATH=Dockerfile.api
ASPNETCORE_URLS=http://0.0.0.0:8080
ASPNETCORE_ENVIRONMENT=Production
SearXng__Url=http://searxng.railway.internal:8080/
Ollama__Url=http://ollama.railway.internal:11434/
```

Ce service reste privé. Dans **Healthcheck Path**, saisir `/health` et utiliser un délai de 300 secondes.

## 2. Service `smartsearch-web`

Ajouter les variables :

```text
PORT=8080
RAILWAY_DOCKERFILE_PATH=Dockerfile.web
ASPNETCORE_URLS=http://0.0.0.0:8080
ASPNETCORE_ENVIRONMENT=Production
Api__Url=http://smartsearch-api.railway.internal:8080/
```

Dans **Healthcheck Path**, saisir `/health` et utiliser un délai de 300 secondes. Dans **Networking**, générer un domaine public pour ce service uniquement.

## 3. Service `searxng`

Ajouter les variables :

```text
PORT=8080
RAILWAY_DOCKERFILE_PATH=Dockerfile.searxng
SEARXNG_PORT=8080
SEARXNG_BIND_ADDRESS=0.0.0.0
SEARXNG_BASE_URL=http://searxng.railway.internal:8080/
SEARXNG_SECRET=<une-longue-valeur-aleatoire>
```

Générer `SEARXNG_SECRET` dans PowerShell :

```powershell
[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
```

Ne pas créer de domaine public pour SearXNG. Dans **Healthcheck Path**, saisir `/healthz` et utiliser un délai de 300 secondes.

## 4. Service `ollama`

Ajouter les variables :

```text
PORT=11434
RAILWAY_DOCKERFILE_PATH=Dockerfile.ollama
OLLAMA_HOST=0.0.0.0:11434
OLLAMA_PULL_MODELS=gemma3:4b,qwen2.5:3b,llama3.2:3b
OLLAMA_MAX_LOADED_MODELS=1
OLLAMA_NUM_PARALLEL=1
OLLAMA_KEEP_ALIVE=-1
```

Attacher un volume Railway au chemin `/root/.ollama`. Le premier démarrage télécharge automatiquement les modèles séparés par des virgules dans `OLLAMA_PULL_MODELS` ; il peut donc prendre plusieurs minutes. Ne pas définir `OLLAMA_MODELS` : ce nom est réservé par Ollama au chemin de stockage. Ne pas créer de domaine public pour Ollama. Dans **Healthcheck Path**, saisir `/api/tags` et utiliser un délai de 900 secondes.

## 5. Ordre conseillé

1. Déployer Ollama et attendre que `/api/tags` réponde.
2. Déployer SearXNG.
3. Déployer l’API.
4. Déployer le Web et générer son domaine public.

## Remarques

- Les conversations sont conservées dans IndexedDB sur le navigateur.
- Les caches API restent en mémoire et sont perdus au redémarrage.
- Ollama fonctionne sur CPU chez Railway et peut être lent. Prévoir suffisamment de RAM.
- Configurer une limite de dépenses dans Railway avant d’activer Ollama en permanence.
