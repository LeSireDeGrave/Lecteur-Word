# Confidentialité Git locale

Installer les hooks avec `python3 tools/git-privacy/install.py` depuis le dépôt. L’installation utilise Git et Python 3. Elle laisse la configuration Git et les hooks tiers en place. Elle refuse de remplacer un hook tiers ou de passer outre un `core.hooksPath` personnalisé. Réinstaller après chaque changement validé du contrôleur ou de sa politique.

Le hook de commit lit les blobs ajoutés ou modifiés dans l’index, même après un ajout forcé. Le hook de message contrôle le texte du commit. Le hook de publication examine les métadonnées, les changements de chaque commit à envoyer et les annotations de tags. Il utilise comme limites les anciens objets fournis par Git pour la destination. Une nouvelle référence sans autre limite dans la même opération implique la lecture de tout son historique local. Les références internes d’outils et de sauvegarde sont exclues de la publication.

La politique associe chaque ressource binaire officielle approuvée à son chemin exact et à son SHA-256. Les tests, exemples, démonstrations et outils internes de qualification restent locaux. Le contrôle refuse ces chemins dans l’index complet, y compris après un ajout forcé. Il vérifie aussi l’arbre de chaque référence préparée pour un envoi. Les exclusions sont indépendantes de l’approbation des ressources officielles.

Pour renouveler une ressource officielle, revoir ses octets et sa provenance, mettre à jour l’empreinte, puis réinstaller les hooks. Les exceptions de détection textuelle portent sur une empreinte de valeur dans un chemin exact.
