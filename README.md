# SmartSearch AI

Assistant de recherche .NET 10, SearXNG et Ollama. Phase 1 : chat local/web et playgrounds.

## Démarrage

```powershell
. .\setup-cli.ps1
docker compose up -d searxng
ollama pull qwen2.5:7b
dotnet run --project SmartSearchAI.Api --urls http://localhost:5080
dotnet run --project SmartSearchAI.Web --urls http://localhost:5090
```

Ouvrir http://localhost:5090. API : http://localhost:5080. SearXNG : http://localhost:8080.
Ollama doit être démarré sur http://localhost:11434. Ne pas envoyer de données confidentielles en mode Web.

## Validation

`dotnet build -m:1 /p:UseSharedCompilation=false` et `dotnet test -m:1`.
Si NuGet est temporairement inaccessible et que les packages sont déjà installés sur Windows, restaurer depuis le cache en lecture seule :
`dotnet restore --source "$env:USERPROFILE\.nuget\packages" -m:1`.
