<div align="center">

<img src="src/LecteurWord/Assets/lecteur-word-logo.png" width="120" alt="Logo officiel de Lecteur Word">

# Lecteur Word

**Un Word à lire ? Un mot : Linux !**

**Lisez. Copiez. Convertissez.**

[Français](#français) · [English](#english) · [Télécharger / Download 2.0.0-rc.1](https://github.com/LeSireDeGrave/Lecteur-Word/releases/tag/v2.0.0-rc.1) · [V1](https://github.com/LeSireDeGrave/Lecteur-Word/releases/tag/v1.0.0-rc.1)

</div>

## Français

Lecteur Word ouvre les DOC Word 97–2003 et les DOCX en lecture seule sous Linux, sans suite bureautique. Sélectionnez plusieurs passages disjoints et copiez-les en texte ou avec mise en forme selon le document et l’application de destination. L’interface graphique propose vingt langues, des thèmes personnalisables et des extensions communautaires. Le lecteur et le CLI autonome exportent en PDF, ODT, EPUB 3, NOVA v27 et Markdown. Le code original est sous licence [MIT](LICENSE).

La préversion **2.0.0-rc.1** est disponible pour Linux x86-64 en AppImage, DEB, RPM et archives TAR.GZ pour l’interface graphique et le CLI. La pagination dépend du profil du fichier et des polices disponibles. Le précontrôle signale les adaptations et les refus. Les limites incluent les WMF sans cadrage exploitable, certaines formes OfficeArt flottantes et les glyphes historiques non résolus. EPUB et Markdown s’adaptent au support de lecture. La parité exacte entre Windows et Linux reste non qualifiée. Certains libellés peuvent s’afficher dans la langue de référence lorsque la traduction manque.

[Installation Linux](docs/installation-linux.md) · [Guide utilisateur](docs/guide-utilisateur.fr.md) · [CLI](docs/lecteur-word-cli.md) · [Catalogue des extensions](https://github.com/LeSireDeGrave/Lecteur-Word-Extensions) · [Sécurité et confidentialité](SECURITY.md) · [Déclaration d’usage de l’IA](AI-DISCLOSURE.md#français)

## English

Lecteur Word opens Word 97–2003 DOC and DOCX files in read-only mode on Linux without an office suite. Select and copy separate passages in plain or formatted text, depending on the document and destination application. The graphical reader offers twenty languages, customizable themes and community extensions. Both the reader and the standalone CLI export PDF, ODT, EPUB 3, NOVA v27 and Markdown. The original code is licensed under [MIT](LICENSE).

Version **2.0.0-rc.1** is a Linux x86-64 prerelease. The downloads include AppImage, DEB, RPM and separate graphical and CLI TAR.GZ archives. Pagination depends on the file profile and available fonts. Preflight reports adaptations and refusals, including cases involving WMF without usable bounds, unsupported floating OfficeArt and unresolved legacy glyphs. EPUB and Markdown reflow to suit the reading medium. Exact Windows and Linux parity remains unverified. Some labels may fall back to source text when a translation is unavailable.

[Download](https://github.com/LeSireDeGrave/Lecteur-Word/releases/tag/v2.0.0-rc.1) · [User guide](docs/user-guide.en.md) · [Extensions](https://github.com/LeSireDeGrave/Lecteur-Word-Extensions) · [Security and privacy](SECURITY.md) · [AI disclosure](AI-DISCLOSURE.md#english)

## Lire et convertir vos documents

**DOC et DOCX → PDF / ODT / EPUB 3 / NOVA / Markdown**

| Format | Pour quoi faire |
|---|---|
| PDF | Partager et imprimer |
| ODT | Modifier librement dans un traitement de texte compatible OpenDocument |
| EPUB 3 | Lire sur une liseuse et publier |
| NOVA | Écrire dans OpusNova, avec le schéma natif v27 |
| Markdown | Conserver le contenu et la structure, avec un diagnostic pour les adaptations de mise en forme |

La commande **Couleur du texte de lecture** règle le contraste à chaud dans les vues de lecture. L’adaptation automatique est active par défaut. Les couleurs de conversion restent celles du document.

Le mode compatible décrit les adaptations avant l’export. La composition paginée couvre les profils documentaires qualifiés. [Guide utilisateur](docs/guide-utilisateur.fr.md) · [Présentation bilingue](docs/presentation.md)

## Une direction visuelle, clairement annoncée

![Maquette de référence de Lecteur Word : thèmes clair et sombre, navigation latérale et commandes par icônes](docs/maquettes/lecteur-word-maquette-clair-sombre.png)

*Maquette approuvée le 20 novembre 2026 : objectif UX du produit, et non capture de l'application, preuve de rendu Word ou démonstration d'exports complets. La candidate applique l’adaptation automatique des couleurs selon le thème et le fond documentaire.*

La référence est conservée sans conversion, en **1672 × 941 pixels**. Son [empreinte et sa provenance](docs/maquettes/README.md) permettent d'en vérifier l'intégrité.

## Ce qui est disponible

| Composant | Profil pris en charge |
|---|---|
| **Inspection DOCX** | Contrôles ZIP/OPC/XML, inventaire structuré avec provenance, diagnostics, manifeste JSON v1 et SHA-256 des médias. |
| **Lecture** | Le moteur compose les pages des DOC et DOCX qui entrent dans les profils pris en charge. Hors profil, les diagnostics indiquent les limites et le lecteur propose la lecture continue lorsque le contenu est lisible. |
| **Polices du document** | Familles Linux réellement chargées, thèmes latins, héritage et substitutions tracées ; fontes TTF incorporées dans un périmètre vérifié. Détails dans [la matrice typographique](docs/polices-et-typographie.md). |
| **Interface Avalonia** | Cinq choix intégrés et thèmes communautaires, vingt langues, sommaire et signets dans le flux simplifié, recherche, diagnostics regroupés avec rapport détaillé. Pages/miniatures et zoom pour le profil composé. Aucun menu classique. |
| **Version / À propos** | Version sémantique, heure UTC et locale, commit réel et état local détectables au build, cible et runtime ; informations embarquées et copiables sans Git à l’exécution. Conversions et licence MIT visibles. Texte de la licence, détails techniques et notices tierces accessibles dans des sections repliées. |
| **Protection des sources** | Ouverture en lecture seule, budgets de ressources, annulation, aucune macro/OLE exécutée ni ressource externe chargée. |
| **PDF** | Export des pages composées par le moteur, avec polices embarquées dans le profil pris en charge. |
| **ODT** | Export éditable en ODF 1.3, avec diagnostic pour les adaptations de structure ou de mise en forme. |
| **EPUB 3** | Export redistribuable, avec diagnostic pour les adaptations de pagination et de présentation. |
| **Contrat OpusNova** | Export de projets NOVA v27. Le protocole d’inspection reste local et versionné. |

Le précontrôle vérifie chaque sortie. Les propriétés essentielles non mappées bloquent l’export lorsque le profil l’exige. Le compteur correspond aux **pages calculées du profil composé**. Le mode simplifié affiche « Sans pages ».

La [pagination expérimentale](docs/pagination-experimentale.md) conserve le texte et ses provenances. Polices, substitutions, alignements, interlignes et contraintes de paragraphes suivent le profil pris en charge. Les miniatures et l’ajustement à la largeur utilisent les pages réellement calculées.

Les numéros des notes sont des repères de lecture, attribués après vérification de la correspondance entre appel et contenu. Ils ne prétendent pas reproduire les redémarrages ou formats Word. En l’absence de valeur enregistrée d’un champ, aucune valeur n’est fabriquée. Le texte original, les instructions et les provenances restent dans l’inventaire et les diagnostics détaillés.

La note s’ouvre dans un espace réservé à droite ou en bas selon la largeur disponible. Fermeture, Échap et retour à l’appel sont accessibles au clavier. Les diagnostics commencent par une synthèse utilisateur ; les informations XML restent accessibles à la demande.

## Limites de compatibilité

La [composition étendue](docs/composition-listes-tableaux-images.md) conserve tableaux à grille, fusions compatibles, lignes entières et en-têtes répétés. [LAYOUT-001C](docs/compatibilite-pagination.md) ajoute justification simple, espacement contextuel, marques de paragraphe, liens textuels, AutoFit mesuré, styles généraux de tableaux et JPEG baseline intégrés avec orientation EXIF contrôlée. AutoFit complexe, styles conditionnels, tableaux imbriqués, partage interne des lignes, habillage des flotteurs, colonnes multiples, placement des notes et recalcul des champs restent non qualifiés. Les corps de commentaires et objets spécialisés restent inventoriés ; les éléments non représentés portent des repères. Les listes et styles sont partiellement interprétés ; substitution de polices possible. Les PNG à palette, JPEG progressifs/CMYK et autres formats hors profil ne sont pas décodés.

La navigation à l’intérieur des tableaux longs, l’impression, la comparaison visuelle avec Word, le lecteur d’écran et les DPI physiques multiples restent partiellement qualifiés. Les profils documentaires ci-dessus délimitent la compatibilité offerte par cette préversion.

Le dossier local **`exemples/` est entièrement exclu de Git**, sous-dossiers compris. Il peut recevoir vos documents de travail. Le lecteur ouvre les DOCX en lecture seule ; la modification du texte nécessite un éditeur externe.

La [matrice de couverture](docs/architecture-et-couverture.md) distingue lecture, inventaire, représentation, refus et éléments non testés.

## Ouvrir depuis le bureau Linux

Le lanceur **Lecteur Word** utilise l’icône fournie et ouvre la version installée pour votre utilisateur. Le raccourci du bureau et l’entrée Applications gardent un chemin stable lors des mises à jour. [Guide utilisateur en français](docs/guide-utilisateur.fr.md) · [English user guide](docs/user-guide.en.md) · [Fabrication des distributions Linux](docs/distribution-linux.md)

## Construire et ouvrir l'application

Prérequis : Linux x64, bibliothèques système habituelles d'Avalonia/Skia et SDK **.NET 10.0.404**. Le runtime ciblé est **10.0.15** ; les versions NuGet sont épinglées et leurs lockfiles sont inclus. Aucun Microsoft Office, LibreOffice ou ONLYOFFICE n'est nécessaire à l'exécution.

Depuis la racine du projet, avec les chemins contenant des espaces entre guillemets :

```sh
# Optionnel : installer le SDK épinglé dans .local/dotnet, après vérification SHA-512
python3 tools/bootstrap-dotnet.py

.local/dotnet/dotnet restore LecteurWord.slnx --packages .local/packages --locked-mode
.local/dotnet/dotnet build src/LecteurWord/LecteurWord.csproj --no-restore -c Release -m:1
.local/dotnet/dotnet run --project src/LecteurWord/LecteurWord.csproj --no-build -c Release
```

Pour ouvrir directement un document local, ajouter `-- "/chemin/document.docx"` à la commande `run`. Si le SDK épinglé est déjà installé, `dotnet` peut remplacer `.local/dotnet/dotnet`.

Une publication autonome locale embarque le runtime .NET ; les dépendances système Linux restent nécessaires :

```sh
.local/dotnet/dotnet publish src/LecteurWord/LecteurWord.csproj -c Release \
  -r linux-x64 --self-contained true -p:PublishTrimmed=false \
  --packages .local/packages -o .local/publish-viewer -m:1

.local/publish-viewer/LecteurWord
```

Aucune association de fichiers ni application par défaut n'est installée ou remplacée automatiquement.

## Inspecter sans interface graphique

Le helper utilise le même cœur OOXML, sans dépendance fonctionnelle au viewer :

```sh
.local/dotnet/dotnet build src/DocxCore.Cli/DocxCore.Cli.csproj --no-restore -c Release -m:1
.local/dotnet/dotnet src/DocxCore.Cli/bin/Release/net10.0/docx-core.dll capabilities

mkdir -p /tmp/lecteur-word-inspection
.local/dotnet/dotnet src/DocxCore.Cli/bin/Release/net10.0/docx-core.dll inspect \
  --input "/chemin/document.docx" \
  --output /tmp/lecteur-word-inspection/resultat-neuf
```

Le dossier final doit être neuf. Le code de sortie **2** signifie « inventaire achevé, qualification sémantique partielle » ; il n'autorise pas un import dans OpusNova et ne signifie pas « document valide ». Les [codes, budgets et données d'échange](docs/contrat-opusnova-v1.md) sont documentés.

## Qualification locale

Les sources des tests, les témoins et les outils de recette sont conservés dans les répertoires locaux ignorés. La solution publique contient les projets nécessaires à la compilation du produit.

## Architecture et documentation

| Projet | Rôle |
|---|---|
| `src/DocxCore` | Inspection bornée et contrat structuré indépendant de toute GUI. |
| `src/DocxCore.Cli` | Helper local hors processus pour l'inspection. |
| `src/DocxFlow` | Projection limitée, composition expérimentale et exporteurs. |
| `src/LecteurWord` | Visionneuse Avalonia en lecture seule. |

- [Architecture et couverture](docs/architecture-et-couverture.md)
- [Récupération, support GitHub et extensions](docs/plateforme.md)
- [Contrat OpusNova v1](docs/contrat-opusnova-v1.md) et [schéma JSON](docs/manifest-v1.schema.json)
- [Sécurité et limites](docs/securite.md)
- [Dépendances et licences](docs/dependances.md)
- [Stratégie DOCX indépendante et retrait du moteur externe](docs/strategie-rendu-docx-independant.md)
- [Provenance des fichiers de test et de la maquette](docs/provenance.md)

## Licence et diffusion

**Les développements originaux de Lecteur Word sont sous licence MIT.** Le texte de la licence figure dans [LICENSE](LICENSE). Les dépendances et polices gardent leurs propres notices. Le logo, la maquette et leurs déclinaisons sont exclus de MIT et suivent les [conditions d’utilisation de l’identité graphique](BRANDING.md). [Contribuer](CONTRIBUTING.md) · [Provenance](docs/provenance.md)

Les versions officielles et leurs empreintes sont disponibles dans les [releases GitHub](https://github.com/LeSireDeGrave/Lecteur-Word/releases).
