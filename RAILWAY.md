# Déploiement Railway

Créer un projet Railway vide, puis quatre services reliés au même dépôt GitHub. Garder une seule réplique par service.

## 1. Service `smartsearch-api`

Configurer **Config as Code** avec `/railway.api.json`, puis ajouter :

```text
PORT=8080
ASPNETCORE_URLS=http://0.0.0.0:8080
SearXng__Url=http://searxng.railway.internal:8080/
Ollama__Url=http://ollama.railway.internal:11434/
```

Ce service reste privé. Son endpoint de santé est `/health`.

## 2. Service `smartsearch-web`

Configurer **Config as Code** avec `/railway.web.json`, puis ajouter :

```text
PORT=8080
ASPNETCORE_URLS=http://0.0.0.0:8080
Api__Url=http://smartsearch-api.railway.internal:8080/
```

Dans **Networking**, générer un domaine public pour ce service uniquement.

## 3. Service `searxng`

Configurer **Config as Code** avec `/railway.searxng.json`, puis ajouter :

```text
PORT=8080
SEARXNG_PORT=8080
SEARXNG_BIND_ADDRESS=0.0.0.0
SEARXNG_BASE_URL=http://searxng.railway.internal:8080/
SEARXNG_SECRET=<une-longue-valeur-aleatoire>
```

Générer `SEARXNG_SECRET` dans PowerShell :

```powershell
[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
```

Ne pas créer de domaine public pour SearXNG.

## 4. Service `ollama`

Configurer **Config as Code** avec `/railway.ollama.json`, puis ajouter :

```text
PORT=11434
OLLAMA_HOST=0.0.0.0:11434
OLLAMA_MODEL=gemma3:4b
```

Attacher un volume Railway au chemin `/root/.ollama`. Le premier démarrage télécharge automatiquement le modèle ; il peut donc prendre plusieurs minutes. Ne pas créer de domaine public pour Ollama.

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
