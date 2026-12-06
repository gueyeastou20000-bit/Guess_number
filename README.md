# Guess the Number — C# (.NET 10 WinForms) Réseau TCP

Jeu **Guess the Number** en C# en réseau **machines contre machines** via le protocole **TCP**, avec interface graphique **Windows Forms**, bornes dynamiques et nombre secret mobile.

## Architecture de la solution (`GuessNumber.slnx`)

- **`src/GuessNumber.Core`** : bibliothèque .NET 10 contenant :
  - `Engine/GuessGameEngine.cs` : bornes dynamiques (`[CurrentMin, CurrentMax]`), déplacement du nombre secret dans les bornes, gestion des tours, chronomètre et bots IA.
  - `Network/GuessTcpServer.cs` & `GuessTcpClient.cs` : serveur et client TCP (JSON délimité par `\n`) + découverte LAN UDP optionnelle.
  - `Storage/JsonGameStorage.cs` : persistance JSON côté hébergeur (`data/sessions/*.json`, `data/history.json`, `data/leaderboard.json`).
- **`src/GuessNumber.App`** : interface graphique WinForms sombre avec :
  - **Hébergeur (Serveur TCP)** : configuration des bornes, du mode de déplacement, du chrono, ajout de bots IA, copie de l'IP LAN et sauvegarde JSON automatique.
  - **Client (Rejoindre une partie)** : connexion IP + Port TCP et scanner LAN intégré.
  - **Jauge dynamique (`RangeBarControl`)** : visualisation temps réel du rétrécissement des bornes `[MIN, MAX]` et des derniers coups.
  - **Historique & Classement (JSON)** : inspection coup par coup de chaque partie sauvegardée (y compris la trajectoire du nombre secret).
- **`tests/GuessNumber.Tests`** : tests unitaires et d'intégration TCP + JSON avec xUnit.

## Commandes

```bash
# Compiler la solution
dotnet build GuessNumber.slnx

# Lancer les tests
dotnet test GuessNumber.slnx

# Démarrer l'application graphique
dotnet run --project src/GuessNumber.App/GuessNumber.App.csproj
```
