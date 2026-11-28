# Versions et licences — audit local

Vérification officielle au 20 novembre 2026 : [.NET 10 LTS, runtime 10.0.15](https://dotnet.microsoft.com/en-us/platform/support/policy), [SDK 10.0.404](https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json), [Open XML SDK 3.5.1](https://www.nuget.org/packages/DocumentFormat.OpenXml/3.5.1), [Avalonia 12.1.6](https://www.nuget.org/packages/Avalonia). Versions épinglées et lockfiles NuGet conservés. Les restaurations n'ont émis aucune alerte NuGet Audit ; cela ne constitue pas un audit de vulnérabilités complet.

Le graphe exact (versions, composants consommateurs, expressions SPDX et hashes NuGet) est généré par `python3 tools/license-inventory.py` dans `.local/qualification/licenses.json` : **29 versions de paquets NuGet**, y compris les actifs optionnels d'autres plateformes. Ceux-ci ne sont pas tous distribués dans le RID Linux.

| Dépendance principale | Version | Licence du paquet |
|---|---|---|
| DocumentFormat.OpenXml / Framework | 3.5.1 | MIT |
| System.IO.Packaging | 10.0.15 | MIT |
| Avalonia, Desktop, Fluent, Inter et backends | 12.1.6 | MIT pour les wrappers ; notices spécifiques des actifs embarqués |
| Avalonia.BuildServices | 11.3.2 | MIT, outil de build |
| SkiaSharp et actifs natifs correspondants | 3.119.4 | MIT pour le wrapper ; notices Skia et composants natifs à préserver |
| HarfBuzzSharp et actifs natifs Linux, Windows et macOS | 15.0.0 | MIT, avec notices natives |
| MicroCom.Runtime | 0.11.6 | MIT |
| Tmds.DBus.Protocol | 0.94.1 | MIT |
| ANGLE Windows optionnel | 2.1.27548.20260419 | Fichier de licences fourni, inventorié en LicenseRef ; hors runtime Linux |
| Microsoft.NETCore.App.Runtime.linux-x64 | 10.0.15 | MIT + THIRD-PARTY-NOTICES.TXT du runtime |

SkiaSharp 3.119.4 reste la ligne utilisée par Avalonia 12.1.6. Les paquets Linux x64 examinés jusqu’à SkiaSharp 4.158.0 contiennent encore libpng 1.6.58. Le correctif amont de CVE-2026-46675 est publié dans libpng 1.6.59. Le filtre de Lecteur Word reconstruit les PNG destinés au décodage et écarte les métadonnées texte compressées et les profils ICC visés par cet avis. Il s’applique aux images de document et aux couvertures externes. Les autres PNG décodés par le lecteur sont des ressources intégrées ou des rasters produits en interne. [Avis libpng](https://github.com/pnggroup/libpng/security/advisories/GHSA-qvg3-h654-xq3j)

Les paquets officiels HarfBuzzSharp 15.0.0 fournissent ensemble les liaisons et les binaires natifs pour le bureau. Le correctif HarfBuzz de GHSA-q4gc-p4hh-3765 est disponible depuis la version 14.0.0. L’actif WebAssembly transitif d’Avalonia reste dans le graphe portable et hors des distributions Linux x64. [Avis HarfBuzz](https://github.com/harfbuzz/harfbuzz/security/advisories/GHSA-q4gc-p4hh-3765)

La police de composition **DejaVu Serif 2.37** est intégrée au module Flow, copiée sans modification depuis le paquet système. SHA-256 `a52c2a69dfc93d0b511b98c1019a57eb3d6a62d328bdf1387f00851b02e3a315`. Sa notice exacte embarquée dans la table de noms est conservée dans `src/DocxFlow/Fonts/LICENSE-DejaVu.txt`, copiée au paquet et aux exports PDF ; le PDF l'inclut aussi dans ses métadonnées. SPDX : `Bitstream-Vera AND LicenseRef-DejaVu-Public-Domain`. Voir la [licence amont](https://dejavu-fonts.github.io/License.html). Le rendu ne substitue plus une version différente de police système. Inter, utilisé pour l'interface via le paquet Avalonia, requiert aussi les notices de police OFL-1.1.

Les bibliothèques système Linux restent nécessaires même avec .NET autonome. La sortie `ldd` du paquet est consignée localement : glibc (LGPL-2.1-or-later), libgcc/libstdc++ (GPL avec GCC-exception), fontconfig (MIT), FreeType (FTL OR GPL-2.0-only), Expat (MIT), zlib (Zlib), bzip2 (bzip2-1.0.6), libpng (libpng-2.0) et Brotli (MIT), notamment. ICU/OpenSSL et les bibliothèques X11/Wayland dépendent du système et du backend réellement chargé. La fermeture exhaustive des notices natives par distribution et la recette de ces backends restent à finaliser avant distribution publique ; une expression MIT NuGet ne remplace pas les licences de code tiers embarqué.

## Nouveau code et OpusNova

**Le code original de Lecteur Word est distribué sous MIT.** Les notices tierces gardent leur portée propre. L’interopérabilité OpusNova repose sur un format de données documenté. [Licence MIT du projet](../LICENSE)

Le runtime natif statique de l’AppImage est un composant de distribution séparé. Il est accompagné de ses licences, des sources correspondantes et d’une procédure de relien. Les notices SkiaSharp, HarfBuzzSharp, .NET, Inter et DejaVu accompagnent les publications qui les utilisent.
