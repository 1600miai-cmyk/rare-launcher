# Rare Launcher

Une petite application Windows pour installer, mettre à jour, ouvrir et désinstaller les apps Rare. Interface en anglais, comme Rare Sniffer et Rare Cutter.

**[Télécharger Rare Launcher](https://github.com/1600miai-cmyk/rare-launcher/releases/latest/download/RareLauncher-Setup.exe)** · Windows 10 et 11, 64 bits, sans droits administrateur.

![Rare Launcher avec Rare Sniffer et Rare Cutter](screenshot.png)

## Comment ça marche

- Le launcher lit `catalog.json` dans ce dépôt, puis la dernière release GitHub de chaque app. Il n'y a pas de serveur.
- **Install** et **Update** téléchargent l'installeur de la release, vérifient sa taille et son SHA-256, puis le lancent en silence.
- **Uninstall** demande une confirmation, puis lance le désinstalleur de l'app.
- Si une app est ouverte, le launcher demande de la fermer. Il ne la ferme jamais de force.
- Quand une nouvelle version du launcher existe, **Update launcher** apparaît en haut. Il se remplace et se rouvre seul.

## Ajouter une app

1. Ajouter une entrée dans `catalog.json`.
2. Ajouter son icône PNG carrée (128 px ou plus) dans `icons/<id>.png`.
3. Décrire sa compilation dans `tools/projects.json`.
4. Pousser sur `main`. L'app apparaît chez tout le monde à la prochaine vérification, sans nouvelle version du launcher.

| Champ de `catalog.json` | Contenu |
| --- | --- |
| `id` | Nom court en minuscules, par exemple `rare-sniffer` |
| `name`, `tagline` | Nom et phrase affichés |
| `repo` | Dépôt sur le compte `1600miai-cmyk`. Aucun autre compte n'est accepté |
| `installer` | Nom du fichier dans la release. `{version}` remplace le numéro |
| `type` | `nsis` ou `inno`, selon l'outil qui a créé l'installeur |
| `uninstallKey` | Clé sous `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall`. Inno ajoute `_is1` à son `AppId` |
| `exe` | Programme à ouvrir, à la racine du dossier d'installation |

## Les règles communes à toutes les apps

- Un dépôt public par app, une release par version, avec le tag `vX.Y.Z` (ou `vX.Y`).
- Dans la release : un installeur `.exe` et `SHA256SUMS.txt`.
- L'installeur s'installe pour l'utilisateur, sans droits administrateur, accepte le mode silencieux et inscrit `DisplayVersion`, `InstallLocation` et `UninstallString` dans Windows.
- Ne pas changer le nom de l'installeur d'une app déjà publiée : les anciennes versions le cherchent pour se mettre à jour.

Une nouvelle app sans installeur peut utiliser [`installer/app.nsi`](../installer/app.nsi), celui du launcher. [`build.ps1`](../build.ps1) montre comment l'appeler.

## Publier une version

Augmenter le numéro de version de l'app, faire le commit, puis depuis ce dossier :

```powershell
.\tools\publish.ps1 rare-cutter C:\chemin\vers\rare-cutter
```

Le script vérifie le dépôt, compile et prépare les fichiers sans rien envoyer. Ajouter `-Publish` pour publier. Il faut Git, GitHub CLI connecté (`gh auth login`), et Inno Setup 6 pour Rare Cutter.

## Développer

```powershell
.\build.ps1 -Test
```

Crée `bin\RareLauncher.exe` et `bin\RareLauncher-Setup.exe` avec le compilateur fourni par Windows et NSIS, puis lance les tests. Ils installent, mettent à jour et retirent une fausse app, « Rare Test ». `work\Tests.exe --online` télécharge et vérifie les vrais installeurs sans les lancer.

| Emplacement | Contenu |
| --- | --- |
| `src/GitHub.cs` | Releases, téléchargement et vérification |
| `src/LocalApps.cs` | Installation, ouverture et désinstallation |
| `src/Catalog.cs` | Lecture et contrôle de la liste des apps |
| `src/MainWindow.cs`, `src/AppRow.cs`, `src/*.xaml` | Interface |
| `src/AssemblyInfo.cs` | Numéro de version du launcher |
