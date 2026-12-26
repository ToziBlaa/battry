# battry

Petit widget pour la barre des tâches Windows 11 : le pourcentage de batterie des périphériques, à gauche des icônes système.

Pour le moment : manette DualSense et DualSense Edge (Bluetooth ou USB).

## Aperçu

Dans la barre des tâches :

![Le widget dans la barre des tâches : manette, jauge et 25 %](docs/barre-des-taches.png)

| Menu du clic droit | Installeur |
|---|---|
| ![Menu du clic droit](docs/menu.png) | ![Fenêtre d'installation](docs/installeur.png) |

## Installation

**[Télécharger battry-setup.exe](https://github.com/ToziBlaa/battry/releases/latest/download/battry-setup.exe)** puis le lancer : ce seul fichier installe tout. Aucun droit administrateur nécessaire.

Windows peut afficher « Windows a protégé votre ordinateur », car le fichier n'est pas signé : « Informations complémentaires » puis « Exécuter quand même ».

Désinstallation depuis Paramètres > Applications.

## Mises à jour

Automatiques à partir de la version 1.1.0 : le widget installe seul la dernière release, au lancement puis toutes les heures.

## Utilisation

- Le widget n'apparaît que lorsqu'une manette est connectée.
- Clic droit : détail, actualiser, lancement au démarrage, quitter.
- Glisser à gauche ou à droite pour le déplacer.
- Masqué quand une application est en plein écran.

## Limites

- La manette ne donne sa batterie que par paliers de 10 % (5, 15, 25 … 95, 100).
- En Bluetooth, la lecture peut faire passer la manette en mode « complet » : certains anciens jeux DirectInput ne la voient alors plus jusqu'à ce qu'on l'éteigne et la rallume.

## Compiler

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Utilise le compilateur C# livré avec Windows, rien à installer.

| Fichier | Rôle |
|---|---|
| `src/Devices.cs` | lecture de la batterie (HID) |
| `src/Widget.cs` | affichage sur la barre des tâches |
| `src/Glyph.cs` | dessin de la manette |
| `src/Updater.cs` | mise à jour automatique |
| `src/Setup.cs` | installeur et désinstalleur |

Publier une nouvelle version : changer le numéro dans `VERSION`, puis lancer `release.ps1`.
