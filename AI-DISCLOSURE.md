# Lecteur Word — Déclaration d’usage de l’IA / AI disclosure

[Français](#français) · [English](#english)

## Français

### Conception et développement

**Les agents d’IA générative ont été utilisés de manière substantielle pour écrire et modifier le code source de Lecteur Word.** LeSireDeGrave, créateur et mainteneur du projet, définit les fonctions du lecteur, oriente l’architecture et tranche les décisions produit. Les choix documentés comprennent la lecture seule et la poursuite d’un moteur DOCX indépendant qui sépare l’inspection (`DocxCore`), la composition (`DocxFlow`) et l’interface Avalonia. L’auteur indique également avoir utilisé ChatGPT pour la maquette et le logo. [Architecture et couverture](docs/architecture-et-couverture.md) · [Décision sur le moteur](docs/strategie-rendu-docx-independant.md) · [Identité graphique](BRANDING.md)

### Contrôle humain

LeSireDeGrave approuve les choix de conception et décide de publier les versions officielles. La provenance du projet documente l’approbation de la maquette de référence le 20 novembre 2026. Pour la recette sur un document réel, le propriétaire a autorisé l’usage d’une copie. Les relevés de qualification consignent les comportements observés, les refus et les cas qui restent à tester. [Provenance](docs/provenance.md) · [Relevé de recette UX](https://github.com/LeSireDeGrave/Lecteur-Word/blob/c38c53757f6707b04b0f487c7627a70e61849dff/docs/ux.md) · [Historique des versions](https://github.com/LeSireDeGrave/Lecteur-Word/releases)

### Tests effectués

- **Tests automatisés ciblés.** Des DOCX synthétiques ont servi à vérifier la conservation du texte Unicode dans l’inventaire et l’émission des diagnostics. Deux témoins couvrant les tableaux imbriqués avec fusions et les images intégrées ou ancrées ont également passé la validation de schéma du SDK Open XML. Des tests Avalonia sans affichage ont vérifié la recherche, le focus et les raccourcis Tab et Échap dans les scénarios documentés. [Architecture et couverture](docs/architecture-et-couverture.md) · [Relevé de recette UX](https://github.com/LeSireDeGrave/Lecteur-Word/blob/c38c53757f6707b04b0f487c7627a70e61849dff/docs/ux.md)
- **Contrôles des exports.** Pour les profils simples testés lors de la V1, des lecteurs PDF indépendants ont contrôlé les PDF, la réouverture des ODT a été vérifiée et EPUBCheck a validé les EPUB selon les règles EPUB 3.3. [Résultats documentés pour la V1](https://github.com/LeSireDeGrave/Lecteur-Word/blob/c38c53757f6707b04b0f487c7627a70e61849dff/README.md#ce-qui-est-disponible)
- **Essai fonctionnel sous Linux.** La recette historique a ouvert une copie autorisée d’un document réel sous X11, à 100 % et à 150 % de mise à l’échelle par processus. Elle a vérifié la lecture, le presse-papiers natif, les thèmes, les langues et le comportement en petite fenêtre. Ces résultats portent sur les scénarios et les versions essayés. Les témoins, outils et résultats détaillés de qualification sont conservés localement. [Relevé de recette UX](https://github.com/LeSireDeGrave/Lecteur-Word/blob/c38c53757f6707b04b0f487c7627a70e61849dff/docs/ux.md) · [Provenance](docs/provenance.md)

### Limites connues

La version Linux `2.0.0-rc.1` est une préversion. La pagination dépend du document et des polices disponibles et peut différer de celle de Microsoft Word. Le précontrôle signale les adaptations et les refus d’export, notamment pour certains WMF sans cadrage exploitable, certaines formes OfficeArt flottantes et les glyphes historiques non résolus. La parité exacte entre Linux et Windows reste à établir. [Notes de version](https://github.com/LeSireDeGrave/Lecteur-Word/releases/tag/v2.0.0-rc.1)

### Maintenance et licence

LeSireDeGrave assume les décisions d’intégration, de correction et de publication. Les anomalies et suggestions passent par les tickets GitHub. Les vulnérabilités se signalent en privé via GitHub Security. Les contributions décrivent les contrôles ciblés exécutés et utilisent des exemples synthétiques ou dont le partage est autorisé. [Tickets GitHub](https://github.com/LeSireDeGrave/Lecteur-Word/issues/new/choose) · [Sécurité](SECURITY.md) · [Contribuer](CONTRIBUTING.md)

Le code original est publié sous licence MIT. Les composants tiers conservent leurs licences et notices, et les visuels officiels suivent les conditions d’usage de l’identité graphique. [Licence MIT](LICENSE) · [Dépendances et notices](docs/dependances.md) · [Identité graphique](BRANDING.md)

## English

### Design and development

**Generative AI agents were used extensively to write and modify Lecteur Word’s source code.** LeSireDeGrave, the project’s creator and maintainer, defines the reader’s features, guides the architecture, and makes product decisions. Documented choices include read-only access and continued development of an independent DOCX engine with separate components for inspection (`DocxCore`), layout (`DocxFlow`), and the Avalonia interface. The author also reports using ChatGPT for the design mockup and logo. [Architecture and coverage](docs/architecture-et-couverture.md) · [Rendering engine decision](docs/strategie-rendu-docx-independant.md) · [Branding](BRANDING.md)

### Human oversight

LeSireDeGrave approves design decisions and decides when to publish official releases. The project’s provenance notes record approval of the reference mockup on 20 November 2026. The owner authorized use of a copy of a real document for functional testing. The qualification records describe observed behavior, refusals, and cases that still need testing. [Provenance](docs/provenance.md) · [UX test record](https://github.com/LeSireDeGrave/Lecteur-Word/blob/c38c53757f6707b04b0f487c7627a70e61849dff/docs/ux.md) · [Release history](https://github.com/LeSireDeGrave/Lecteur-Word/releases)

### Tests performed

- **Targeted automated tests.** Synthetic DOCX files were used to check Unicode text preservation in the inventory and to check diagnostics. Two fixtures covering nested tables with merges and inline or anchored images also passed schema validation with the Open XML SDK. Headless Avalonia tests checked search, focus, and the Tab and Escape keys in the documented scenarios. [Architecture and coverage](docs/architecture-et-couverture.md) · [UX test record](https://github.com/LeSireDeGrave/Lecteur-Word/blob/c38c53757f6707b04b0f487c7627a70e61849dff/docs/ux.md)
- **Export checks.** For the simple profiles tested in V1, independent PDF readers checked the PDFs, ODT files were reopened to verify them, and EPUBCheck validated the EPUB files against EPUB 3.3 rules. [Documented V1 results](https://github.com/LeSireDeGrave/Lecteur-Word/blob/c38c53757f6707b04b0f487c7627a70e61849dff/README.md#ce-qui-est-disponible)
- **Functional testing on Linux.** A historical test run opened an authorized copy of a real document on X11 at 100% and 150% per-process scaling. It checked reading, the native clipboard, themes, languages, and small-window behavior. These findings apply to the scenarios and versions tested. Fixtures, tools, and detailed qualification results are kept locally. [UX test record](https://github.com/LeSireDeGrave/Lecteur-Word/blob/c38c53757f6707b04b0f487c7627a70e61849dff/docs/ux.md) · [Provenance](docs/provenance.md)

### Known limitations

Linux version `2.0.0-rc.1` is a prerelease. Pagination depends on the document and available fonts and may differ from Microsoft Word. Preflight reports export adaptations and refusals, including cases involving WMF images without usable bounds, some floating OfficeArt shapes, and unresolved legacy glyphs. Exact parity between Linux and Windows remains unverified. [Release notes](https://github.com/LeSireDeGrave/Lecteur-Word/releases/tag/v2.0.0-rc.1)

### Maintenance and license

LeSireDeGrave is responsible for decisions about integrating changes, fixing issues, and publishing releases. Bugs and suggestions go through GitHub Issues. Vulnerabilities are reported privately through GitHub Security. Contributions describe the targeted checks performed and use synthetic examples or samples that contributors have permission to share. [GitHub Issues](https://github.com/LeSireDeGrave/Lecteur-Word/issues/new/choose) · [Security](SECURITY.md) · [Contributing](CONTRIBUTING.md)

The original code is released under the MIT License. Third-party components retain their licenses and notices, and official graphics follow the project’s branding terms. [MIT License](LICENSE) · [Dependencies and notices](docs/dependances.md) · [Branding](BRANDING.md)
