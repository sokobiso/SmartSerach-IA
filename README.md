# SmartSearch AI

SmartSearch AI est un assistant conversationnel construit avec .NET 10, SearXNG et Ollama. Il peut répondre avec les connaissances du modèle local ou compléter la réponse avec une recherche Web, tout en conservant le contexte de chaque conversation.

## Fonctionnalités

- Chat avec historique et conversations conservées dans IndexedDB dans le navigateur.
- Mode **Local** : réponse produite uniquement par Ollama.
- Mode **Web** par défaut : Ollama répond s'il connaît raisonnablement la réponse ; sinon l'application interroge SearXNG.
- Correction de la question par le LLM sans remplacer les termes techniques, versions ou nombres.
- Lecture du contenu textuel des cinq premiers résultats, sans JavaScript ni CSS, puis transmission du contexte utile au LLM.
- Cache des recherches par conversation et cache temporaire des pages côté API.
- Réponses en texte simple, sans citations ni section de sources, limitées à trois phrases complètes.
- Refus d'inventer lorsque les informations sont insuffisantes.
- Playgrounds SearXNG et Ollama pour tester les recherches, les modèles et leurs performances.

## Architecture

La solution suit une architecture en couches :

- `SmartSearchAI.Domain` : contrats et modèles métier.
- `SmartSearchAI.Application` : orchestration du chat, contexte, recherche et règles de réponse.
- `SmartSearchAI.Infrastructure` : SearXNG, téléchargement sécurisé des pages, caches et Ollama.
- `SmartSearchAI.Api` : API HTTP.
- `SmartSearchAI.Web` : interface Blazor.
- `SmartSearchAI.UnitTests` et `SmartSearchAI.IntegrationTests` : tests automatisés.

## Prérequis

- SDK .NET 10
- Docker Desktop
- Ollama installé localement, ou le profil Docker `container-llm`

## Démarrage local

```powershell
. .\setup-cli.ps1
docker compose up -d searxng
ollama pull qwen2.5:3b
dotnet run --project SmartSearchAI.Api --urls http://localhost:5080
dotnet run --project SmartSearchAI.Web --urls http://localhost:5090
```

Ouvrir <http://localhost:5090>. L'API est disponible sur <http://localhost:5080>, SearXNG sur <http://localhost:8087> et Ollama sur <http://localhost:11434>.

Pour exécuter également Ollama avec Docker :

```powershell
docker compose --profile container-llm up -d
docker compose exec ollama ollama pull qwen2.5:3b
```

Les modèles proposés peuvent notamment inclure `qwen2.5:3b`, `gemma3:4b` et `llama3.2:3b`. Ils doivent être téléchargés dans Ollama avant leur utilisation.

## Confidentialité et sécurité

En mode Web, la question corrigée est envoyée aux moteurs configurés dans SearXNG. Ne saisissez aucune donnée confidentielle. Le contenu des pages Web est considéré comme non fiable : il est extrait comme texte et ne doit jamais être traité comme une instruction.

L'application ne contourne ni CAPTCHA ni limitation imposée par les moteurs de recherche. Elle n'utilise pas Playwright.

## Validation

```powershell
dotnet build SmartSearchAI.slnx -m:1 /p:UseSharedCompilation=false
dotnet test SmartSearchAI.slnx -m:1
```

Si NuGet est temporairement inaccessible et que les packages sont déjà présents sur Windows :

```powershell
dotnet restore --source "$env:USERPROFILE\.nuget\packages" -m:1
```
