# Rare Launcher

Une petite application Windows pour installer, mettre à jour, ouvrir et désinstaller les apps Rare. Interface en anglais, comme Rare Sniffer et Rare Cutter.

**[Télécharger Rare Launcher](https://github.com/1600miai-cmyk/rare-launcher/releases/latest/download/RareLauncher-Setup.exe)** · Windows 10 et 11, 64 bits, sans droits administrateur.

![Rare Launcher avec Rare Sniffer et Rare Cutter](screenshot.png)

## Comment ça marche

- Le launcher lit `catalog.json` dans ce dépôt, puis la dernière release GitHub de chaque app. Il n'y a pas de serveur.
- **Install** et **Update** téléchargent l'installeur de la release, vérifient sa taille et son SHA-256, puis le lancent en silence.
- **Uninstall** demande une confirmation, puis lance le désinstalleur de l'app.
- Si une app est ouverte, le launcher demande de la fermer. Il ne la ferme de force que si la personne clique sur **Close it now**, pendant la désinstallation complète.
- Le bouton **Update**, en haut, cherche les nouvelles apps et les mises à jour. Si une nouvelle version du launcher existe, il se remplace et se rouvre seul. Une fenêtre le propose aussi à l'ouverture (**Update** ou **Later**).
- La petite fenêtre « i » a son propre bouton, **Check for launcher updates**, qui ne regarde que le launcher et le met à jour.
- Chaque app garde son propre bouton **Update**.
- La dernière release publiée fait foi, même si son numéro est plus petit : toutes les apps sont reparties de 1.0. Les launchers 1.2.4 et plus anciens ne proposent que des numéros plus grands.

## Ajouter une app

1. Ajouter une entrée dans `catalog.json`.
2. Ajouter son icône PNG carrée (128 px ou plus) dans `icons/<id>.png`.
3. Décrire sa compilation dans `tools/projects.json`.
4. Pousser sur `main`. L'app apparaît chez tout le monde à la prochaine vérification, sans nouvelle version du launcher.

Quand une nouvelle version du launcher est livrée avec une liste modifiée, augmenter aussi `revision` : le launcher ignore une liste en ligne dont la révision est plus ancienne que la sienne.

| Champ de `catalog.json` | Contenu |
| --- | --- |
| `id` | Nom court en minuscules, par exemple `rare-sniffer` |
| `name` | Nom affiché |
| `tagline` | N'est plus affiché, mais reste obligatoire : les launchers 1.1 et plus anciens refusent une liste sans lui |
| `windows` | Facultatif. Numéro de build du plus ancien Windows accepté, par exemple `17763` (Windows 10, version 1809). Sur un Windows plus ancien, le launcher l'explique au lieu de lancer l'installeur |
| `section` | Facultatif. Range l'app sous une barre repliée portant ce nom, par exemple `Miscellaneous` |
| `repo` | Dépôt sur le compte `1600miai-cmyk`. Aucun autre compte n'est accepté |
| `installer` | Nom du fichier dans la release. `{version}` remplace le numéro |
| `type` | `nsis` ou `inno`, selon l'outil qui a créé l'installeur |
| `uninstallKey` | Clé sous `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall`. Inno ajoute `_is1` à son `AppId` |
| `background` | Facultatif. Pour une app qui reste près de l'horloge sans fenêtre : l'option qui la démarre ainsi, par exemple `--background`. Le launcher la ferme alors lui-même (message `WM_CLOSE`) avant une mise à jour ou une désinstallation, puis la relance après la mise à jour |
| `exe` | Programme à ouvrir, à la racine du dossier d'installation |

## Les règles communes à toutes les apps

- Un dépôt public par app, une release par version, avec le tag `vX.Y.Z` (ou `vX.Y`).
- Dans la release : un installeur `.exe` et `SHA256SUMS.txt`.
- L'installeur s'installe pour l'utilisateur, sans droits administrateur, accepte le mode silencieux et inscrit `DisplayVersion`, `InstallLocation` et `UninstallString` dans Windows.
- Ne pas changer le nom de l'installeur d'une app déjà publiée : les anciennes versions le cherchent pour se mettre à jour.

- Tous les installeurs ont la même fenêtre. `tools/wrap.ps1` la place devant l'installeur NSIS ou Inno de l'app, sans changer son nom ni ses options silencieuses. Elle ajoute aussi la fenêtre de désinstallation (`RareUninstall.exe`).
- Une mise à jour ne recrée pas un raccourci effacé du bureau.

Une nouvelle app sans installeur peut utiliser [`installer/app.nsi`](../installer/app.nsi), celui du launcher. [`build.ps1`](../build.ps1) montre comment l'appeler.

## Publier une version

Augmenter le numéro de version de l'app, faire le commit, puis depuis ce dossier :

```powershell
.\tools\publish.ps1 rare-cutter C:\chemin\vers\rare-cutter
```

Le script vérifie le dépôt, compile et prépare les fichiers sans rien envoyer. Ajouter `-Publish` pour publier. Rare Sniffer se publie aussi avec ce script : son workflow GitHub tourne sous Linux et ne peut pas ajouter la fenêtre commune. Very Rare Grabber se publie avec son propre workflow, qui utilise `tools/wrap.ps1` de ce dépôt. Il faut Git, GitHub CLI connecté (`gh auth login`), et Inno Setup 6 pour Rare Cutter (ou son chemin dans la variable `ISCC`).

## Développer

```powershell
.\build.ps1 -Test
```

Crée `bin\RareLauncher.exe` et `bin\RareLauncher-Setup.exe` avec le compilateur fourni par Windows et NSIS, puis lance les tests. Ils installent, mettent à jour et retirent une fausse app, « Rare Test ». `work\Tests.exe --only Update` ne lance que les tests dont le nom contient ce mot. `work\Tests.exe --online` télécharge et vérifie les vrais installeurs sans les lancer.

| Emplacement | Contenu |
| --- | --- |
| `src/GitHub.cs` | Releases, téléchargement et vérification |
| `src/LocalApps.cs` | Installation, ouverture et désinstallation |
| `src/Catalog.cs` | Lecture et contrôle de la liste des apps |
| `src/MainWindow.cs`, `src/AppRow.cs`, `src/*.xaml` | Interface |
| `src/PanelWindow.cs`, `src/Panel.xaml` | Petite fenêtre commune à l'installation et à la désinstallation |
| `src/UninstallWindow.cs` | Choix : retirer le launcher seul, ou avec toutes les apps |
| `setup/` | Fenêtre de l'installeur, au design du launcher. Le travail est fait par `installer/app.nsi`, caché dedans |
| `src/AssemblyInfo.cs` | Numéro de version du launcher |
