# Architecture

Web Blazor → API REST → Application → interfaces Domain / Application ← Infrastructure HTTP.
Le mode Local appelle uniquement Ollama. Le mode Web génère une requête, interroge SearXNG, normalise les sources puis construit un contexte borné pour Ollama. Aucune exécution de contenu web ni navigation automatique.
Les services internes restent privés en production. Les URLs sont configurées côté serveur.
