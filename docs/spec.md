# Adria MO : spécification (v0.10, 2026-12-03)

> Outil de **maîtrise d'ouvrage citoyenne** pour l'immeuble Adria : constater, dater et suivre les
> défauts des parties communes (malfaçons, dégradations, insalubrité, pannes à répétition), suivre
> les travaux, chiffrer ce que coûtent les interventions répétées, et en rendre compte au bailleur.
>
> Nom : **Adria MO** (« Adria maîtrise d'ouvrage »), dépôt `adria-mo`, licence MIT, dépôt public.
> Les questions encore ouvertes sont au § 12.

---

## 1. Pourquoi

Le bailleur ne contrôle pas les travaux qu'il commande : une peinture laissée en plan depuis trois
mois (bandes de masquage encore en place, bas des murs pas repeints), une porte de hall réparée
trois fois par un technicien et toujours cassée. Personne ne trace ces faits. Sans trace, on ne peut
pas dire **depuis quand** ça dure, **combien de fois** on est intervenu, ni **combien ça a coûté**.

L'application fait ce travail de maîtrise d'ouvrage à la place de celle qui manque :

1. **Constater** : une photo ou un texte, daté, rangé dans un dossier par problème.
2. **Suivre** : l'historique du dossier (signalé, intervention, « réparé », cassé de nouveau…).
3. **Chiffrer** : estimer le coût cumulé des interventions, pour le mettre en balance avec une
   vraie solution (« 7 passages de technicien sur la porte = ~1 000 € ; une caméra = ~400 € »).
4. **Rendre compte** : une page publique où tous les locataires voient l'état d'avancement, des
   tableaux de bord, et des mails réguliers au bailleur.

**Périmètre : les parties communes uniquement.** Jamais les logements privés, jamais les personnes.

## 2. Deux portes : la page publique et l'administration

- **Page publique** (sans connexion) : les constats et leur état d'avancement, consultables par tous
  les locataires (lien, QR code dans le hall). Rien d'autre n'y est visible.
- **Administration** (derrière une connexion, jamais liée depuis la page publique) : tout le reste.

| Rôle | Qui | Connexion | Ce qu'il peut faire |
|---|---|---|---|
| **Visiteur** | n'importe quel habitant | aucune | Lire les constats publiés ; **signer une pétition** (§ 14), seule action sans compte. Plus tard (§ 6) : proposer une photo ou un constat, soumis à une **modération stricte par l'IA** et à validation. |
| **Administrateur** | un ou deux habitants impliqués dans la vie de l'immeuble | identifiant + mot de passe, ou téléphone appairé (§ 4.1) | Tout sur le contenu : créer, modifier, fusionner, clore un constat ; ajouter des pièces ; valider les propositions des visiteurs ; saisir les interventions et les signalements au bailleur ; préparer les mails. |
| **Super-administrateur** | toi | identifiant + mot de passe (+ TOTP en option) | Tout ce que fait un admin, plus : comptes et rôles, réglages (barème, modération, SMTP), journal de modération, suppression définitive. |

- **Pas de connexion Google** : un voisin peu à l'aise avec l'informatique pourrait hésiter à donner son compte Google, et un compte local
  suffit pour deux ou trois personnes. Le super-admin crée les comptes des administrateurs.

### 2.1 Comptes et mots de passe

Le super-admin crée le compte d'un administrateur avec un **mot de passe provisoire** qu'il lui donne
de vive voix ; ensuite, c'est l'administrateur qui gère son mot de passe, seul.

- **Premier passage obligé** : à la première connexion avec un mot de passe provisoire, l'administrateur
  doit en choisir un nouveau ; rien d'autre n'est accessible avant.
- **Changer son mot de passe** à tout moment (« Mon compte »), en redonnant l'ancien. Changer ou
  réinitialiser un mot de passe **ferme toutes les autres sessions** (un téléphone perdu ne reste pas
  connecté).
- **Mot de passe oublié** : le super-admin le réinitialise (nouveau mot de passe provisoire, même
  passage obligé). Personne ne peut lire un mot de passe, pas même le super-admin ; l'application
  n'envoie jamais de mot de passe par mail.
- **Règles** (recommandations NIST SP 800-63B et OWASP) : au moins 12 caractères, jusqu'à 128, espaces
  et accents permis (une phrase se retient mieux qu'un mélange de symboles) ; pas d'obligation de
  majuscule ou de chiffre ; refus des mots de passe trop courants, faits d'un seul caractère répété ou
  contenant l'identifiant ; pas d'expiration périodique.
- **Stockage** : jamais en clair ni dans un journal ; empreinte salée et lente (PBKDF2-HMAC-SHA512,
  210 000 itérations, sel propre à chaque compte), par ASP.NET Core Identity ; une empreinte ancienne
  est recalculée toute seule à la connexion suivante si le réglage se durcit.
- **Contre les essais en série** : compte bloqué 15 minutes après 5 échecs ; nombre de tentatives
  limité par adresse ; même message d'erreur que l'identifiant existe ou non.
- **Session** : cookie `HttpOnly`, `Secure`, `SameSite=Strict`, valable 14 jours glissants ; les
  requêtes qui modifient quelque chose portent en plus un en-tête propre à l'application.
- **Premier compte** : le super-admin est créé au premier démarrage à partir d'un identifiant et d'un
  fichier secret monté dans le conteneur, jamais du dépôt.

## 3. Le modèle : ce qu'on manipule

- **Constat** (le dossier d'un problème) : titre, catégorie, emplacement, gravité, statut,
  **date de première constatation** (= date de prise de vue de la plus ancienne photo, pas la date de
  saisie), « ouvert depuis N jours », équipement concerné (facultatif), visible ou non sur la page
  publique.
- **Pièce** (une observation versée au dossier) : photo(s) et/ou texte, **date de prise de vue**
  (lue dans l'EXIF), date de dépôt, auteur, statut de modération. On garde l'**empreinte SHA-256**
  du fichier original et l'original lui-même : la pièce est horodatée et non modifiable, ce qui lui
  donne du poids face au bailleur (ce n'est pas un constat d'huissier, mais c'est traçable).
- **Équipement** (facultatif) : « porte du hall bât. B », « ascenseur cage A ». Il relie les constats
  successifs sur un même objet : c'est lui qui fait apparaître la **récurrence**.
- **Intervention** : date, qui (prestataire, technicien du bailleur), nature, résultat
  (« réparé », « provisoire », « sans effet »), **coût estimé** (§ 7).
- **Signalement au bailleur** : date, canal, référence éventuelle, réponse obtenue. Les mails envoyés
  par l'application (§ 9) s'y inscrivent tout seuls.
- **Chantier** : un ensemble de travaux suivis (« réfection peinture cage B ») qui regroupe des
  constats, avec ses étapes, ses réserves et sa réception.

**Catégories de départ** (modifiables) : peinture et finitions, portes et fermetures, ascenseur,
éclairage, électricité, propreté, encombrants, poubelles, nuisibles, humidité et fuites, sécurité et
incendie, dégradations, extérieurs.

**Emplacements** : bâtiment / cage / étage / zone (hall, palier, escalier, ascenseur, local poubelles,
caves, parking, extérieurs). Listes réglables dans l'administration ; la structure réelle de
l'immeuble est saisie dans la base, jamais dans le dépôt.

**Statuts d'un constat** : `ouvert` → `signalé au bailleur` → `intervention prévue` → `en cours` →
`résolu (vérifié)` → `clos`, avec `rouvert` quand ça recasse. Seul un admin passe à « résolu »,
**après vérification sur place** : on ne croit pas l'entreprise sur parole.

## 4. Le parcours principal : constater depuis un téléphone

C'est la fonction de base, faite d'abord pour le mobile.

1. Bouton **« Constater »** toujours visible.
2. **Prendre une photo** (appareil photo du téléphone, directement depuis la page) ou en choisir
   plusieurs dans la galerie.
3. L'application propose : **ajouter à un constat existant** (les constats ouverts du même
   emplacement, avec leur vignette) **ou créer un nouveau constat**.
4. Catégorie et emplacement en quelques touches, un commentaire facultatif (la dictée du clavier
   suffit).
5. Envoi. L'**original** part tel quel (c'est lui qui porte l'empreinte et la date de prise de vue) ;
   le serveur en tire la **version publiée** (réduite, ≈ 300 Ko, sans aucune métadonnée, donc sans
   GPS) et une vignette. Une réduction dans le navigateur avant l'envoi, pour la 4G, pourra venir
   avec l'envoi différé (§ 4.1).

### 4.1 Faire venir les photos d'un téléphone sans manipulation

Un administrateur sans forfait de données prend ses photos avec l'appareil photo de son téléphone,
hors ligne, et retrouve sa wifi chez lui. Le but : qu'il n'ait ni mot de passe à taper sur le téléphone, ni fichier à transférer à la main.

- **Appairer son téléphone par QR code** (une seule fois) : dans l'administration, sur un
  ordinateur, « Ajouter mon téléphone » affiche un QR code. Il le scanne avec l'appareil photo :
  le téléphone s'ouvre sur l'application, déjà connecté (un jeton propre à cet appareil, révocable
  depuis l'administration). Il n'a jamais tapé son mot de passe sur le téléphone. Le code sert une
  seule fois et dix minutes au plus ; il voyage dans le fragment de l'adresse (après `#`), qu'aucun
  serveur ne reçoit. La session du téléphone dure 90 jours sans utilisation ; « Retirer » le
  téléphone (dans « Mon compte ») la ferme à sa requête suivante, comme se déconnecter depuis le
  téléphone. Un mot de passe changé ferme les autres téléphones ; un mot de passe réinitialisé par
  le super-admin (téléphone perdu) les ferme tous.
- **« Ajouter à l'écran d'accueil »** depuis Chrome : le site s'installe avec son icône, comme une
  appli (PWA). **Ce n'est pas une appli du Play Store** : c'est le site lui-même, consultable dans
  n'importe quel navigateur ; l'installation est facultative et ne fait qu'ajouter l'icône, le
  partage depuis la galerie et l'envoi au retour de la wifi.
- **Partager depuis la galerie** : il sélectionne ses photos dans la galerie → *Partager* →
  **Adria MO**. L'application s'ouvre et les montre : un geste « Envoyer » les fait partir dans une
  **boîte « À classer »** (une page d'un autre site peut, elle aussi, envoyer des photos au même
  endroit : rien ne part sans que leur propriétaire les ait vues ; 50 photos par partage au plus). (Fonction de Chrome sur Android, la
  cible. Sur iPhone, rien de spécifique : le bouton « Ajouter des photos » ouvre la galerie.)
- **Envoi automatique dès la wifi** : si la photo est prise depuis l'application sans réseau, elle
  attend dans le téléphone et part toute seule au retour de la wifi. Sans réseau, ou quand le serveur
  de l'immeuble est arrêté, l'administration s'ouvre quand même (gardée dans le téléphone), le temps
  de prendre ou de choisir des photos. Une photo sur laquelle le serveur échoue est réessayée, puis
  mise de côté après trois échecs : elle ne bloque pas les suivantes. Se déconnecter efface les photos
  qui attendent encore (après avertissement), pour qu'elles ne partent jamais sous le nom d'un autre. Le
  navigateur ne distingue pas la wifi des données mobiles : la photo part dès que le réseau revient,
  ce qui revient au même pour un téléphone sans forfait de données.
- **Classer ensuite, au calme** (sur le téléphone ou l'ordinateur) : la boîte « À classer » trie les
  photos **par date de prise de vue** et les regroupe en **séries** (photos prises à quelques minutes
  d'écart = probablement le même problème) ; il rattache chaque série à un constat existant ou
  nouveau d'un geste. La date retenue est celle de la photo : un constat fait lundi et déposé jeudi
  reste daté de lundi. Les photos sans date de prise de vue attendent à part. La boîte est commune
  aux administrateurs : chacun peut classer les photos de l'autre ; une photo écartée est effacée,
  original compris.
- **QR codes d'emplacement** (pour tout le monde) : une petite étiquette par lieu (hall B, palier 3,
  local poubelles). La scanner ouvre la page de ce lieu : les constats en cours à cet endroit, et
  « Constater ici » avec l'emplacement déjà rempli.

## 5. La page publique

- **Liste des constats** : en tête, les chiffres de l'immeuble (défauts ouverts, le plus ancien,
  ceux qui reviennent) qui mènent au tableau de bord ; des filtres en pastilles par catégorie ; un tri
  (les plus anciens, ceux qui reviennent, les plus récents) ; des cartes avec une grande photo, le
  statut, l'ancienneté dont la couleur fonce avec le temps et la récidive (« constaté 4 fois en
  110 jours »). Mobile d'abord.
- **Fiche d'un constat** : trois chiffres (ouvert depuis, fois constaté, jours entre deux fois) et
  l'historique en frise : chaque jour où le défaut a été constaté, ses photos et l'écart avec le
  précédent (« constaté de nouveau, 33 jours plus tard ») ; plus tard, les interventions, les
  signalements et le coût cumulé.
- **Tableau de bord** (§ 8).
- Français d'abord ; la traduction à la lecture du forum d'Adria pourra être reprise plus tard.

## 6. Contributions des visiteurs et modération (verticale ultérieure)

Un visiteur peut ajouter une photo ou proposer un constat, sans compte. Garde-fous, repris du forum
d'Adria qui les a déjà éprouvés :

- **Anti-robot** (Cloudflare Turnstile) et **limite de fréquence** par adresse IP (hachée).
- **Modération IA de chaque photo et de chaque texte** avant toute publication :
  - contenu inacceptable (nudité, obscénité, insulte, violence) → **rejeté**, avec le bannissement
    progressif du forum ;
  - **personnes reconnaissables, noms sur les boîtes aux lettres, plaques d'immatriculation**
    → file de validation (protection des personnes, RGPD) ;
  - **hors sujet** (la photo ne montre ni une partie commune ni un défaut) → rejeté ;
  - **doublon** : l'IA compare avec les constats ouverts et propose de rattacher la pièce au bon
    dossier.
- Une pièce **ajoutée à un constat existant** est publiée si l'IA n'y trouve rien à redire ; **un
  nouveau constat proposé par un visiteur attend toujours** la validation d'un admin.
- L'IA est celle du forum d'Adria : **l'API OpenAI**, appelée par le back-end (la clé est un secret
  du back-end, jamais dans le dépôt ni dans le navigateur). `omni-moderation-latest` (gratuit) juge
  le texte et les images (nudité, violence, haine) ; `gpt-4o-mini` juge le hors-sujet, les personnes
  reconnaissables et les doublons, pour quelques centimes par mois à ce volume. L'abonnement Claude
  n'est pas utilisé par l'application.
- Le texte public reste **factuel** : on décrit l'état des lieux, on ne nomme personne. C'est ce qui
  protège contre un reproche de diffamation.

## 7. Chiffrage des interventions

- Un **barème** réglable : déplacement d'un technicien, heure de main-d'œuvre, remplacement d'une
  serrure, d'un ferme-porte, d'un luminaire, nettoyage d'un tag, etc.
- Chaque intervention reçoit un **coût estimé** : par défaut celui du barème, ajustable ; l'IA peut
  proposer une fourchette, toujours affichée comme **estimation**.
- Par constat et par équipement : **coût cumulé**, nombre de passages, intervalle moyen entre deux
  pannes ; comparaison avec une solution durable saisie par l'admin.

## 8. Tableaux de bord (KPI)

Un **tableau de bord public**, calculé dans le navigateur à partir de la photographie publiée (il
reste en ligne back-end arrêté). Une « fois » est un jour où un défaut a été constaté : plusieurs
photos du même jour comptent une fois ; un défaut constaté 2 fois ou plus « revient ». Déjà là
(sur les données de la verticale 1) : les défauts ouverts, le plus ancien, l'ancienneté médiane, ceux
qui reviennent et les constats des 30 derniers jours ; « Ce qui revient » (les trois défauts ouverts qui
reviennent le plus, avec leurs jours de constat sur une frise des six derniers mois et l'intervalle moyen) ; les constats
mois par mois (nouveaux et revenus) ; un anneau par grande famille (sécurité et accès, équipements,
propreté et hygiène, bâti et entretien) ; le poids de chaque catégorie et de chaque lieu, rechutes
comprises ; l'ancienneté par tranche. Chaque graphique donne ses chiffres en tableau.

À venir avec le suivi et le chiffrage :

- Constats ouverts, et **depuis combien de temps** (médiane, le plus ancien, répartition par âge).
- Par catégorie, emplacement, équipement : où ça casse le plus.
- Délais : constat → signalement → intervention → résolution vérifiée.
- **Taux de réouverture** et **coût cumulé estimé** des interventions à répétition.
- Courbe des constats ouverts au fil des mois.

## 9. Mails au bailleur

Une **tâche planifiée dans le back-end**, au modèle de **Mailarr** (l'outil fait pour le dossier des
poubelles), dont le mécanisme est repris dans Adria MO. Un **envoi planifié** (« routine ») est :

- des **destinataires** (À, Cc, Cci), un **objet** et un **corps** : le modèle de mail, avec des variables
  `{{nom}}` (liste ci-dessous) ;
- une **fréquence** et une heure, lues dans le fuseau du bâtiment : **chaque jour ouvré**, **chaque semaine**
  (un jour de la semaine) ou **chaque mois** (un jour du mois, de 1 à 28) ;
- un interrupteur (en pause / actif).

Règles :

- **Rien n'est rejoué** : si le serveur était arrêté à l'heure prévue, l'envoi part une seule fois au
  redémarrage, jamais un par échéance manquée. Une routine créée, ou sortie de sa pause, n'envoie rien pour
  une échéance déjà passée. Après un échec, nouvel essai dix minutes plus tard, puis vingt, puis quarante :
  **quatre essais au plus par échéance** (un mot de passe révoqué ne doit pas devenir des centaines de
  connexions refusées par jour). Un « envoyer maintenant » reste possible, et la dernière erreur est montrée
  dans l'administration.
- **Ce que le mail contient**, rempli depuis la base : les constats **nouveaux** depuis le dernier envoi,
  les constats **ouverts** avec leur âge, les **photos nouvelles** en pièces jointes, un lien vers la fiche
  publique de chacun. Les photos jointes sont les **copies publiées**, sans GPS ni métadonnées (jamais
  l'original, qui porte la position), nommées `constat-12-3.jpg` (la troisième photo du constat 12) ; au-delà
  d'un plafond de nombre et de poids (réglable), les plus récentes sont gardées, le mail dit combien de photos
  sont restées dehors et renvoie vers la fiche. Les constats que l'administrateur garde pour lui (§ 12,
  verticale 1a) n'y figurent pas.
- Variables : `{{date}}`, `{{nouveauxConstats}}` (liste), `{{nombreNouveaux}}`, `{{constatsOuverts}}` (liste
  avec l'âge), `{{nombreOuverts}}`, `{{photosJointes}}`, `{{photosRestees}}`, `{{lienPublic}}`. Les
  interventions, les coûts et les signalements s'y ajouteront avec les verticales 2 et 3. Une variable
  inconnue est signalée à l'enregistrement, jamais envoyée telle quelle.
- **Texte brut** : le mail est un texte, avec ses pièces jointes (lisible partout, copiable dans un
  recommandé). Pas de mise en forme HTML.
- **Aperçu fidèle** avant envoi : l'objet, le corps, l'expéditeur, les destinataires, les copies et la liste
  des photos, produits par le code même de l'envoi ; **envoi immédiat** possible, qui n'use pas l'échéance.
- Envoyé **à ton nom par ton serveur SMTP**, réglé dans le déploiement (`ADRIAMO__MAIL__*`) : `HOST` et
  `FROM` (l'adresse de l'expéditeur : ensemble, sans eux rien ne part), `PORT` (587 par défaut), `SECURITY`
  (`StartTls` par défaut ; `None` réservé à l'attrape-mails du bac à sable, refusé avec un identifiant),
  `USERNAME` et `PASSWORDFILE` (ensemble : le mot de passe est lu dans un **fichier monté**, comme Mailarr),
  `FROMNAME`, `PUBLICURL` (l'adresse de la page publique, sans `/` final, en http ou https : sans elle, aucun
  lien dans les mails ; une valeur invalide empêche le démarrage), `ADMINURL` (l'adresse de l'administration,
  même forme, chemin de l'administration compris : le lien du mail de rappel de la messagerie, § 15), `MAXPHOTOS` (10 par défaut) et
  `MAXPHOTOMEGABYTES` (15 par défaut, de 1 à 25). Sans SMTP réglé, l'administration le dit et rien ne part.
- **Historique** : chaque envoi (planifié ou immédiat), réussi ou non, est journalisé avec la date, l'objet,
  le nombre de destinataires et de photos et les constats cités. L'inscription dans l'historique de chaque
  constat (« signalé au bailleur le… ») viendra avec les signalements (verticale 2) ; le journal en est la
  source.
- Qui : un administrateur prépare, aperçoit et envoie ; les réglages SMTP sont ceux du déploiement.
- Plus tard : un **rapport PDF** d'un constat ou d'une période, pour un recommandé, une réunion ou un
  huissier.

## 10. Architecture

### 10.1 Le besoin : la page publique ne tombe jamais

Le back-end est hébergé chez toi : il peut s'arrêter (redémarrage, mise à jour, coupure de courant
ou de box). **La page publique doit rester visible quand il est arrêté** : le tableau des constats,
leurs photos et leur avancement. L'administration, elle, peut être indisponible pendant ce temps.

D'où deux parties qui vivent à deux endroits :

| | **Partie publique** | **Partie administration** |
|---|---|---|
| Contenu | tableau des constats, fiches, photos publiées, avancement, tableau de bord | saisie, CRUD, comptes, boîte « À classer », mails, modération |
| Où | **chez Cloudflare** : front sur Cloudflare Pages, données sur R2 | **chez toi** : un conteneur .NET + sa base |
| Si ta machine est arrêtée | **toujours visible** (données de la dernière publication) | indisponible ; les photos prises dans l'appli attendent dans le téléphone |

### 10.2 Publier plutôt que mettre en cache

Un simple cache du CDN devant le back-end ne garantit rien : Cloudflare peut retirer une page de son
cache quand il veut, et la page n'y est pas encore si personne ne l'a visitée récemment. Quand le
back-end tombe, une partie du site tombe avec lui, au hasard.

On fait donc l'inverse : **le back-end publie**. À chaque changement d'un constat publié, il écrit
une **photographie des données publiques** chez Cloudflare :

- `constats.json` : les constats publiés, leur frise, leur statut, et la date de publication (« à jour au 27/11 à 14:05 ») ; les indicateurs du tableau de bord en sont calculés dans le navigateur (§ 8) ;
- les photos publiées (réduites, sans GPS) et leurs vignettes, nommées par leur empreinte : elles ne
  changent jamais ; elles restent pourtant une journée au plus dans les caches, pour qu'une photo
  retirée de la page publique (un visage, un nom) ne reste pas visible longtemps.

Publication déclenchée après chaque modification (regroupée sur une trentaine de secondes), et au
moins une fois par jour ; une publication qui échoue est signalée dans l'administration et retentée. Le front public ne lit **que** cette photographie, jamais le
back-end : il marche pareil, que ta machine soit allumée ou non.

Seules les données publiques sortent : rien de l'administration, aucun compte, aucune pièce
non validée, aucun original de photo.

**Une seule exception : signer une pétition (§ 14).** La page d'une pétition lit son texte et son nombre
de signatures dans la photographie, comme le reste, et reste donc lisible back-end arrêté. Seules les
actions du signataire (demander et résoudre le puzzle, demander à signer, confirmer, retirer) appellent
l'API ; back-end arrêté, le formulaire dit de réessayer plus tard ou de signer sur papier, et rien n'est enregistré. Ces
appels (cinq routes) sont les seuls ouverts sans compte : pas de cookie, l'en-tête propre à l'application exigé, et, quand la partie
publique est servie depuis une autre adresse que le back-end, **un seul autre site autorisé**
(`ADRIAMO__PETITIONS__PUBLICORIGIN`). Aucune autre route n'accepte de requête d'un autre site.

### 10.3 Les briques

| Brique | Choix |
|---|---|
| Front | **Astro + Tailwind v4 + TypeScript**, comme Adria (§ 10.5), PWA (§ 4.1). Partie publique : pages statiques qui lisent `constats.json`, plus des composants web à intégrer ailleurs. Partie admin : îlots React qui appellent l'API. |
| Hébergement du front | **Cloudflare Pages** (gratuit), déployé par la CI |
| Données publiques | **Cloudflare R2** (10 Go gratuits, aucun frais de sortie), écrit par le back-end par l'API S3 |
| Back-end | **C# / .NET**, API minimale ASP.NET Core, ASP.NET Core Identity ; contient aussi la publication, les mails planifiés (§ 9) et plus tard la modération (API OpenAI, § 6) |
| Base | **SQLite** dans un volume (comme Mailarr), par Entity Framework Core et ses migrations (qu'ASP.NET Core Identity utilise déjà) ; PostgreSQL possible plus tard |
| Photos | originaux (avec empreinte SHA-256) et versions publiées dans le volume ; seules les versions publiées partent sur R2 |
| Exposition de l'API | **tunnel Cloudflare** : connexion sortante, aucun port ouvert, adresse IP cachée, HTTPS |
| Livraison | image `ghcr.io/maflabs38/adria-mo` pour le back-end ; front sur Pages, par la CI |

Adresses (production) : la partie publique sous `adria-residents.fr/constats` (§ 10.5) ou sur sa
propre adresse. **L'administration et son API sont servies sous une même adresse** (un sous-domaine
d'`adria-residents.fr`, la zone est déjà chez Cloudflare) : les pages d'administration et `/api/` y
sont routées par le tunnel vers le serveur statique de la maison (le même que celui du bac à sable :
le front construit et le passage vers `/api/`). Le cookie de session et l'en-tête propre à
l'application n'ont ainsi besoin d'aucune autorisation entre sites (CORS). La version envoyée sur
Cloudflare Pages ne contient pas les pages d'administration.

Coût : 0 € (Pages, R2, tunnel en formule gratuite). Les clés d'écriture R2 sont un secret du
back-end (fichier monté), jamais dans le dépôt.

### 10.4 Bac à sable

- Deux conteneurs sur la machine de test, comme en production : le **back-end** et un **serveur statique**
  (nginx) qui sert le front et la photographie publiée dans un dossier local (à la place de Pages et
  de R2). On peut y vérifier la promesse : **on arrête le back-end, la page publique reste en ligne**.
- Une adresse fixe sur le réseau local, et un sous-domaine en HTTPS derrière le proxy de la maison (HTTPS : nécessaire pour l'appareil photo, le partage depuis la galerie et
  l'installation sur le téléphone) à envoyer aux premiers testeurs.
- Comptes : un super-admin et un admin, mots de passe simples (bac à sable seulement).
- Données : de vraies photos de l'immeuble, chargées dans la base du bac à sable.
- Mails : vers un attrape-mails (rien ne part chez le bailleur pendant les essais).

### 10.5 Intégration dans Adria Résidents : un seul site en apparence

Objectif : un habitant qui navigue sur `adria-residents.fr` ne voit **qu'un site**, alors que les
parties « constats » viennent d'Adria MO, déployé à part. Trois conditions :

**1. Le même front des deux côtés.** La partie publique d'Adria MO est faite comme Adria :
**Astro + Tailwind v4**, mêmes couleurs (`brand`, `accent`), même police (Baloo 2), même en-tête,
même largeur de page, mobile d'abord. L'administration est dans le même projet Astro, en composants
React chargés seulement sur ces pages (les « îlots » d'Astro).

**2. Un habillage commun, écrit une seule fois.** Le thème (variables Tailwind), l'en-tête, le menu
et la mise en page sortent d'Adria dans un **petit paquet partagé** (`adria-ui`) que les deux sites
utilisent. Le menu y est décrit une fois : Vivre ensemble, Salubrité, Forum, **Constats**. Changer
une couleur ou ajouter un onglet change les deux sites.

**3. Deux façons d'intégrer, à combiner :**

| | **Par chemin** (pages entières) | **Par composant** (morceaux dans une page d'Adria) |
|---|---|---|
| Ce que voit l'habitant | `adria-residents.fr/constats`, `/constats/42` : des pages d'Adria comme les autres, onglet « Constats » dans le menu | un bloc « Derniers constats » ou « Où en sont les travaux » sur l'accueil d'Adria, ou dans la page Salubrité (constats de nuisibles) |
| Comment | Cloudflare envoie le chemin `/constats/*` du domaine d'Adria vers le front d'Adria MO (règle de routage dans la zone, ou quelques lignes dans le Worker d'Adria). Adria MO est construit avec le chemin de base `/constats`. | Adria MO fournit des **composants web** (`<adria-constats-recents limite="3">`, `<adria-constats-tableau>`) : Adria ajoute une balise `<script>` et la balise du composant, rien d'autre |
| Données | la photographie publiée sur R2 (§ 10.2) | la même photographie |
| Si ta machine est arrêtée | toujours visible | toujours visible |

Les composants web marchent dans n'importe quelle page, quel que soit son outil : ils pourront aussi
servir ailleurs (un autre site, l'affiche du hall avec un écran…). Écarté : l'**iframe**, qui se voit
(hauteur fixe, double défilement sur mobile, styles différents).

Ce qui reste à décider le jour de l'intégration (sans incidence sur le code d'Adria MO, qui est
prêt pour les deux) : où vit le paquet `adria-ui` (dans le dépôt d'Adria MO, public, publié sur npm,
est le plus simple pour qu'Adria, privé, l'utilise) et la langue (Adria a 13 langues sous
`/<langue>/` ; Adria MO commence en français, avec des adresses prévues pour les langues).

En attendant l'intégration, Adria MO a sa propre adresse et le même habillage : on peut le montrer à
un premier testeur tel quel.

### 10.6 Production, plus tard

Front sur Cloudflare Pages, données publiques sur R2, back-end sur ton cluster ou une VM derrière le
tunnel, sauvegarde du volume (base + photos originales) vers le serveur de sauvegarde de la maison,
**sauf le dossier `keys/`** : les clés qui signent les sessions n'en sortent pas (une sauvegarde lue
par un tiers ne permet pas de fabriquer une session ; une restauration déconnecte tout le monde, y
compris les téléphones appairés).

## 11. Dépôt public, qualité et contribution

Le dépôt est **public** : un étudiant en informatique du voisinage pourra lire le code et
proposer des PR. On le traite comme un vrai projet, au niveau de Portarr.

- **Création par `github-template`** : dépôt, branches `main` et `develop` protégées, gitflow
  (`feat/*`, `fix/*` → `develop` → `main`), modèles de PR et d'issues, Dependabot, labels.
- **Fichiers d'un projet ouvert** : `LICENSE` (MIT), `README.md` (lancer le projet en local en une
  commande), `CONTRIBUTING.md`, `SECURITY.md`, `CLAUDE.md`.
- **CI exigeante** (une PR n'est fusionnable que tout au vert) :
  - .NET : build sans avertissement avec les règles SonarAnalyzer, `dotnet format` ;
    tests xUnit v3 (unitaires et d'intégration avec `WebApplicationFactory`), seuil de couverture ;
  - front : ESLint (SonarJS, a11y), Prettier, TypeScript strict, `astro check`, tests Vitest ;
  - **tests de bout en bout** Playwright en écran mobile sur les parcours clés (constater, partager
    puis classer, publier) ;
  - **tests de mutation** (Stryker.NET et Stryker JS, modèles `mutation-dotnet` / `mutation-node`) ;
  - SonarQube (quality gate), **CodeQL**, gitleaks ;
  - les **agents de revue** du dépôt commun `review-kit` (`ai-review.yml`, version épinglée, qui liste les agents) et `review-decisions`, comme sur les autres projets ; le modèle de menace du projet est `docs/THREAT-MODEL.md`.
- **Ce qu'impose un dépôt public** :
  - **le dépôt ne contient que le code et la structure** : aucune donnée, aucun secret, aucune
    adresse email, aucune vraie photo, aucun rapport. Tout cela vit dans la base et le volume. Les
    données de test sont fictives ;
  - **un contributeur extérieur passe par un fork**. Une branche de ce dépôt exécute ses propres
    workflows avec les secrets (jeton Claude, jeton SonarQube) : un collaborateur pourrait modifier un
    workflow sur sa branche et les lire avant toute relecture. Les PR d'un fork ne reçoivent aucun
    secret : la CI y tourne sans SonarQube ni agents de revue. Pour les lancer, le mainteneur relit
    les workflows de la PR, puis pousse la branche dans le dépôt. Le droit de collaborateur est réservé à
    quelqu'un à qui l'on confierait ces jetons ;
  - `CODEOWNERS` : toi sur la CI, les workflows et le déploiement.

## 12. Décisions prises et questions ouvertes

Décidé le 2026-11-27 : modération par l'**API OpenAI** comme le forum d'Adria (pas l'abonnement
Claude, réservé aux agents de revue de la CI) ; nom **Adria MO** (dépôt `adria-mo`), licence MIT, dépôt public ; back-end
.NET chez toi, partie publique publiée chez Cloudflare (§ 10) ; front Astro comme Adria, intégrable
(§ 10.5) ; **Android d'abord** (le téléphone du premier administrateur), rien de spécifique pour l'iPhone ; un site
consultable dans le navigateur, **pas d'appli du Play Store**.

Décidé le 2026-11-27 (verticale 1a) : la base passe par **Entity Framework Core et ses migrations**
plutôt que FluentMigrator (ASP.NET Core Identity s'appuie déjà dessus) ; le téléphone envoie
**l'original de la photo** (il porte l'empreinte et la date), le serveur en tire la version publiée
(la réduction dans le navigateur, pour la 4G, viendra avec l'envoi différé) ; l'administration et
son API partagent une adresse (§ 10.3) ; une photo de plus de 40 millions de pixels est refusée ;
l'adresse d'un constat est `…/constat/?n=42` (une page statique lit le numéro ; `…/constats/42`
pourra venir plus tard, en redirection) ; un constat est **visible sur la page publique par défaut**,
l'administrateur décoche s'il veut le garder pour lui ; le cookie de session est toujours `Secure` :
l'administration passe par HTTPS, y compris dans le bac à sable ; les pages publiques sont, elles
aussi, des îlots React (la logique est dans `web/src/lib`) : les composants web de la verticale 7
les envelopperont ou réutiliseront cette logique.

Décidé le 2026-11-27 (verticale 1b) : l'appairage, la boîte « À classer » et l'envoi différé sont
précisés au § 4.1. Le service d'arrière-plan du navigateur (*service worker*) ne couvre que
l'administration : les pages publiques n'en ont pas, et rien de l'API n'est jamais gardé dans le
téléphone. Les clés qui signent les cookies de session sont gardées dans le volume de données, à
côté de la base : une mise à jour du back-end ne déconnecte personne, et surtout pas les téléphones
appairés.

Décidé le 2026-12-03 : les agents de revue, leurs règles (trois niveaux : bloquant, à corriger, détail ; deux
tours) et le vérificateur du registre viennent du dépôt commun `review-kit`, comme pour les autres projets de
l'organisation, à une version épinglée dans `ai-review.yml`. Le projet garde son modèle de menace
(`docs/THREAT-MODEL.md`) et une note par agent (`.claude/review/`) ; ces fichiers sont ceux du mainteneur.

Décidé le 2026-12-03 (mails, § 9) : le mécanisme de Mailarr est **repris dans Adria MO** (une seule base, les
constats sont là, pas de second service à relier) plutôt que de faire envoyer les mails par l'instance Mailarr
existante ; les mails passent **avant le suivi et le chiffrage** (verticales 2 et 3), car leur contenu
(nouveaux constats, constats ouverts, photos) n'a besoin que de ce qui existe ; les interventions et les
coûts s'y brancheront ensuite. Les destinataires chez le bailleur se saisissent dans l'administration.

Décidé le 2026-12-03 (messagerie, § 15) : une **messagerie réservée aux administrateurs**, d'abord un fil
commun très simple, avec un rappel par mail facultatif quand des messages restent sans lecture ; pas de message
venu des voisins, pas de Jitsi ; la visio avec partage d'écran est au § 16, dans le navigateur.

Décidé le 2026-12-03 (visio, § 16) : la visio est **dans l'application**, en WebRTC entre navigateurs, sans Jitsi ni
service tiers ; le back-end ne porte que les petits messages de mise en relation, jamais l'image ni le son.

Encore ouvert :

1. La structure de l'immeuble (bâtiments, cages, étages, équipements) : à saisir dans le bac à sable,
   pas dans le dépôt.
2. **Durée de conservation des signatures** d'une pétition terminée (noms, adresses, logements) : à
   fixer avant la mise en production (§ 14). D'ici là, rien n'est supprimé tout seul, sauf une
   signature non confirmée (7 jours) ou retirée (aussitôt).

Décidé le 2026-12-03 (pétitions) : l'utilisateur veut une **vraie pétition officielle**, mais **très
simple**, pour une population peu à l'aise avec le numérique et en partie analphabète : un prénom, un
nom, une adresse mail, un gros bouton, des phrases courtes (§ 14). La preuve est celle d'une signature
simple confirmée par mail, **pas** d'une signature électronique qualifiée (qui exige un prestataire
agréé et payant) ; les signatures sur papier sont saisies par un administrateur. Pas de code d'immeuble
ni de signature dessinée, jugés trop compliqués. Réalisée avant les verticales 2 et 3, à sa demande.

## 13. Découpage en verticales (une démo et une PR chacune)

1. **Constater**, en deux PR successives :
   - **1a** : comptes admin et super-admin avec la gestion des mots de passe (§ 2.1) ; constats et
     pièces (photos depuis le téléphone, date de prise de vue lue dans l'EXIF, empreinte de
     l'original) ; publication de la photographie publique (§ 10.2) ; page publique (liste et
     fiche, « ouvert depuis ») ; bac à sable, où la page publique reste en ligne back-end arrêté.
   - **1b** : appairage du téléphone par QR code, installation sur l'écran d'accueil, partage depuis
     la galerie, envoi différé, boîte « À classer » avec les séries. → *C'est ce qu'on envoie au
     premier administrateur.*
2. **Suivi** : interventions, signalements, chantiers, statuts, équipements et récurrence ; QR codes
   d'emplacement.
3. **Chiffrage et tableaux de bord** : barème, coûts cumulés, KPI.
4. **Mails** (réalisée avant les verticales 2 et 3, voir § 12) : envois planifiés au modèle de Mailarr,
   aperçu, envoi immédiat, historique ; le rapport PDF viendra à part.
5. **Contributions des visiteurs** : Turnstile, modération IA par OpenAI (comme le forum), doublons,
   file de validation.
6. **Production** : front sur Cloudflare Pages, publication sur R2, tunnel vers le back-end,
   sauvegardes.
7. **Intégration dans Adria Résidents** : paquet `adria-ui` partagé, onglet « Constats » servi sous
   `/constats`, composant « Derniers constats » sur l'accueil d'Adria.
8. **Pétitions** (réalisée avant les verticales 2 et 3, voir § 12) : signature sur la page publique
   confirmée par mail, reçu avec code de contrôle, retrait, signatures papier, liste à remettre.
9. **Messagerie entre administrateurs** (prototype, § 15) : un fil commun, les messages non lus, un rappel par
   mail.
10. **Visio entre administrateurs** (prototype, § 16) : une salle dans le navigateur, image, son et partage
    d'écran, sans Jitsi.

---

## 14. Pétitions

Une **pétition** est un texte que les habitants signent sur la page publique, avec le nombre de
signataires. Elle est **officielle** (on sait qui a signé, une fois par personne, et que le texte n'a
pas changé) et **très simple** : le public visé est peu à l'aise avec le numérique, parfois illettré.

### 14.1 Le parcours du signataire

1. Il ouvre la pétition (l'accueil annonce celle qui est ouverte), lit le texte, remplit **trois champs**
   (prénom, nom, adresse mail) et un quatrième facultatif (cage et étage), **glisse le morceau d'un petit
   puzzle à sa place** (§ 14.5), puis appuie sur **« Je signe »**.
2. Le serveur lui envoie un **mail de confirmation**. Il ouvre le lien et appuie sur **« Je confirme »** :
   la signature compte alors. Ouvrir le lien ne confirme rien (un logiciel de messagerie qui ouvre les
   liens ne doit signer pour personne) ; le secret du lien est dans la partie `#` de l'adresse, qui ne
   va jamais dans un journal de serveur.
3. Il reçoit un **reçu** : sa référence (`P4-0008`), la date et l'heure, **le code de contrôle du texte
   signé** (son empreinte SHA-256), et un lien pour **retirer** sa signature. Le retrait **efface** son nom et son adresse.

Les phrases sont courtes, les caractères grands, un seul bouton par écran, chaque erreur dite sous le
champ en français simple. La page ne contient aucune règle de validation : c'est le back-end qui juge et
dont les codes sont traduits.

### 14.2 La preuve, et ce qu'elle n'est pas

- Le texte est **figé à l'ouverture**, avec son empreinte (titre et texte, fins de ligne et espaces de
  bord ignorés) : si un seul mot change, l'empreinte change. Elle est sur la page, dans chaque reçu et
  dans la liste remise, sous le nom de **« code de contrôle »** (le mot « SHA-256 » n'y paraît ni à l'écran ni dans le mail).
- Chaque signature a une **référence**, une **date de confirmation** et l'**adresse confirmée** (une
  seule signature par adresse et par pétition).
- La **liste à remettre** (imprimée ou enregistrée en PDF par le navigateur) porte le texte, chaque
  signature qui compte (référence, nom, logement, date, origine « mail confirmé » ou « papier »),
  le code de contrôle du texte et **le code de contrôle de la liste** : retirer, ajouter ou modifier un nom après
  l'impression la change.
- **Ce n'est pas une signature électronique qualifiée** (règlement eIDAS), qui demande un prestataire
  agréé, payant et lourd pour les signataires. C'est une signature simple, confirmée par une adresse
  mail ; l'apprécier est l'affaire de celui qui la reçoit. Si un jour il faut mieux, ce sera un autre
  mécanisme, et une décision.

### 14.3 Les signatures sur papier

Beaucoup d'habitants n'ont pas de mail ou ne savent pas s'en servir. Un administrateur **saisit les
signatures recueillies sur feuille** (prénom, nom, cage et étage) : elles comptent aussitôt, sont
marquées **« sur papier »** partout, et il garde les feuilles scannées comme preuve.

### 14.4 Les règles

- Une pétition est **en préparation** (privée, le texte peut changer), puis **ouverte** (publique, le texte
  ne change plus), puis **terminée** (publique, plus de signature). Pas de retour en arrière ; seule une
  pétition en préparation se supprime.
- Le public ne voit que **le texte, le nombre de signatures et le code de contrôle** : jamais un nom, une adresse
  ou un logement (la photographie publiée n'a aucun champ pour cela).
- Une **signature non confirmée** est oubliée **7 jours après le dernier lien envoyé**
  (`ADRIAMO__PETITIONS__PENDINGDAYS`) : un nom et une adresse ne sont pas gardés pour rien. Il n'y a pas de
  tâche de fond : le ménage se fait à chaque demande de signature, à chaque ouverture d'un lien de
  confirmation (même d'un lien inconnu ou trop ancien) et quand un administrateur ouvre la liste des pétitions (donc même pour une pétition
  terminée). Une signature retirée est effacée aussitôt.
- Quelqu'un qui **signe deux fois** n'est compté qu'une fois ; il reçoit un mail « vous avez déjà signé »
  avec sa référence. Le serveur répond de la même façon dans tous les cas : il ne révèle pas si une
  adresse a déjà signé. Un mail n'est pas renvoyé à la même signature avant **2 minutes**, et le serveur
  n'envoie pas plus de **200 mails par heure** pour les pétitions, tous mails confondus (confirmations, « déjà
  signé », reçus ; `ADRIAMO__PETITIONS__MAILSPERHOUR`, compté en mémoire : un redémarrage le remet à zéro) :
  au-delà, la page dit que beaucoup de monde signe et propose de réessayer plus tard ou de signer sur papier ;
  un reçu qui n'a pas pu partir pour cette raison repart quand le signataire rouvre son lien.
- Si le mail de confirmation ne peut pas partir (quelle que soit la raison : serveur absent, adresse
  refusée), le signataire est prévenu et rien n'est compté ; si c'est le reçu, la signature compte, la page
  le dit et donne la référence, et le reçu repart quand le signataire rouvre son lien.
- Après la fermeture, un signataire peut encore retirer sa signature ; personne ne peut plus confirmer.

### 14.5 Contre les abus

**Un puzzle avant « Je signe »** : une image avec un trou et un morceau à glisser dedans, avec le doigt,
la souris ou les flèches du clavier, sans rien à lire. Le serveur le dessine (une image inventée à chaque
fois, jamais une photo de l'immeuble), garde en mémoire où est le trou, et donne un **ticket** quand le
morceau est à moins de 6 pixels du trou **et** que le geste ressemble à une main (au moins 0,35 s et trois
positions : un script saute). Un puzzle ne répond **qu'une fois**, juste ou faux : on ne peut pas essayer
des positions ; il vaut cinq minutes ; un ticket paie **une** signature. Une faute dans le formulaire ne
coûte pas le puzzle (le ticket n'est dépensé qu'après la vérification des champs). Pas plus de 4 000
puzzles en attente à la fois ; le tout est en mémoire (un redémarrage les oublie, la page en redemande un).
Le puzzle n'est demandé qu'au moment où le signataire commence à écrire dans le formulaire : lire la page ne
coûte rien au back-end. C'est un garde-fou « maison », sans service extérieur, et il a des limites assumées :
un robot qui devine au hasard passe environ une fois sur dix (la tolérance de 6 pixels sur une centaine de
places possibles), et un robot qui sait lire l'image passe à coup sûr. Contre ceux-là, la confirmation par
mail, le plafond de mails et les limites ci-dessous restent les défenses. Une personne qui ne voit pas
l'écran ne peut pas le résoudre : elle signe sur papier auprès d'un administrateur.

Aussi : un champ que personne ne voit (seul un robot le remplit) ; une limite de demandes par minute et par
adresse IP (`ADRIAMO__PETITIONS__SIGNATURESPERMINUTE`, 10 par défaut ; le puzzle a une limite trois fois plus
large, puisqu'une signature en fait trois appels) ; une signature par adresse ; des noms refusés quand ils
contiennent un chiffre, un `@`, une barre ou une forme d'adresse web (`http`, `www`, `mot.domaine`) ; les
initiales (« J. Dupont ») restent permises. Turnstile viendra avec les contributions des visiteurs (§ 6).

### 14.6 Données personnelles

Le nom, l'adresse mail et le logement d'un signataire sont des données personnelles, **collectées avec son
accord** (il appuie sur le bouton, deux fois) et **non publiées**. Il peut les faire effacer seul, par le
lien de son reçu, ou en le demandant à un administrateur, qui supprime la signature. La durée de
conservation après la fin d'une pétition reste à fixer (§ 12, question 2).

### 14.7 Dans l'administration

La page « Pétitions » permet de rédiger, ouvrir et terminer une pétition, de voir ses signatures (avec les
adresses et celles qui attendent leur confirmation), d'ajouter une signature papier, d'en supprimer une, et
d'ouvrir la **liste à remettre**.

### 14.8 Réglages

L'envoi des mails demande `ADRIAMO__MAIL__HOST`, `FROM` et **`PUBLICURL`** (les liens des mails y pointent,
§ 9). Sans cela, la page dit que la signature par mail est indisponible et propose le papier. Le reste :
`ADRIAMO__PETITIONS__PUBLICORIGIN` (l'adresse du site public quand elle diffère de celle du back-end, sans
chemin, par exemple `https://residents.example.org`), `SIGNATURESPERMINUTE` (1 à 1 000, 10 par défaut),
`MAILSPERHOUR` (1 à 10 000, 200 par défaut), `PENDINGDAYS` (1 à 60, 7 par défaut). Côté front,
`PUBLIC_ADRIAMO_API_URL` désigne l'API que la page de signature appelle quand elle est servie ailleurs.

---

## 15. Messagerie entre administrateurs

Un **prototype très simple** : un fil de discussion **commun à tous les administrateurs**, pour se parler
sans sortir d'Adria MO. **Réservé aux administrateurs** : aucun message ne vient d'un voisin, rien n'est
publié, et la page publique n'en sait rien (§ 10.2).

- **Écrire et lire** : un message est un texte de 1 à 2 000 caractères, daté, avec le nom de son auteur. La
  page « Messagerie » montre le fil (les 200 derniers messages) ; les messages des autres arrivent seuls,
  par une relecture toutes les cinq secondes (pas de connexion permanente dans ce prototype). Pas de
  modification ni de suppression, pas de pièce jointe.
- **Non lu** : chaque administrateur a son propre repère de lecture. Un message écrit par soi n'est jamais
  « non lu », et écrire vaut lire ce qui précède. La page note tout comme lu quand elle est ouverte et
  visible ; le menu affiche le nombre de messages non lus (relu toutes les 30 secondes) et le fil montre où
  commencent les nouveaux.
- **Rappel par mail** (réglage personnel, **désactivé par défaut**) : l'administrateur choisit un délai
  (**15 minutes, 1 heure ou 4 heures**) et l'adresse où écrire (les comptes n'en ont pas : elle se saisit
  ici). Si le plus ancien message non lu attend depuis ce délai, **un mail** lui dit combien de messages
  l'attendent et de la part de qui, **jamais ce qu'ils disent**, avec le lien de la page quand `ADMINURL`
  est réglé. **Un seul mail par série de messages non lus** : il n'en repart un autre qu'après lecture,
  puis de nouveaux messages. Il part par le même serveur SMTP que les autres mails (§ 9) ; sans SMTP réglé,
  la page le dit et rien ne part. Le contrôle se fait chaque minute. **Un mail qui n'a pas pu partir n'est pas
  renvoyé** pour la même série de messages (une adresse refusée ne doit pas devenir mille quatre cents essais
  par jour) : la page « Messagerie » dit que le dernier rappel n'est pas parti, et un échec n'arrête pas les
  rappels des autres. Enregistrer **une autre adresse** efface l'échec affiché et donne aux messages en
  attente un nouvel essai ; enregistrer les mêmes réglages ne change rien.
- **Plus tard**, en PRs séparées : un fil par sujet ou par constat. La visio est au § 16.

---

## 16. Visio entre administrateurs

Un **prototype** de salle de visio **réservée aux administrateurs**, dans le navigateur : l'image de la caméra,
le son et le **partage d'écran**, pour se parler et se montrer un constat ou un courrier sans quitter Adria MO.
**Pas de Jitsi ni de service tiers** : le produit reste un seul conteneur. Rien n'est enregistré, et rien de
la visio n'est public (§ 10.2).

- **Une salle, quatre personnes au plus.** Chaque participant est relié directement à chacun des autres
  (WebRTC, de navigateur à navigateur) : chacun envoie sa vidéo à chaque autre, donc la salle reste petite.
  Un onglet de plus compte pour une personne de plus. Une cinquième personne reçoit « La salle est pleine ».
- **Ce que le back-end porte** : seulement la **mise en relation** (qui est dans la salle et les messages
  « offre », « réponse » et « adresses réseau » que deux navigateurs s'échangent), gardée **en mémoire**
  (un redémarrage vide la salle). Le navigateur demande des nouvelles chaque seconde (relecture, pas de
  connexion permanente dans ce prototype) ; un navigateur silencieux depuis plus de 20 secondes sort de la
  salle. Les messages sont limités (16 384 caractères, 200 en attente, les plus anciens sont jetés) et n'arrivent qu'à leur destinataire ;
  personne ne peut agir pour le navigateur d'un autre compte. Le son et l'image ne passent jamais par le serveur
  (sauf par un relais TURN, s'il y en a un).
- **Dans la page « Visio »** : la liste des personnes dans la salle, « Rejoindre la salle », puis une
  vignette par personne avec l'état de la liaison, « Couper le micro », « Couper la caméra », « Partager mon
  écran » (absent sur les navigateurs qui ne savent pas le faire, comme beaucoup de téléphones) et « Quitter ».
  Le partage remplace l'image de la caméra dans la liaison existante, sans rappeler. Sans caméra, le micro
  seul est partagé ; sans micro ni caméra, on voit et on entend les autres sans qu'ils nous voient.
- **Il faut une connexion sécurisée** (HTTPS, ou `localhost`) : le navigateur refuse sinon l'accès à la
  caméra ; la page le dit.
- **Réglages** : sans rien, deux navigateurs sur le même réseau se trouvent (le bac à sable). Par Internet
  il faut un serveur **STUN** : `ADRIAMO__VISIO__STUNURLS` (adresses `stun:hôte:port` séparées par des virgules).
  Quand un pare-feu bloque la liaison directe, un relais **TURN** (par exemple coturn, à installer à part) se
  règle par `TURNURLS` (`turn:` ou `turns:`) et `TURNSECRETFILE` (le secret partagé du relais, lu dans un
  **fichier monté**), qui vont ensemble. Le relais est réglé en `use-auth-secret` : l'application ne donne jamais
  le secret au navigateur, elle lui remet un **identifiant éphémère** (valable huit heures, de la forme
  `expiration:compte`, avec son mot de passe calculé par HMAC-SHA1 du secret). Un secret illisible ou vide laisse la
  salle ouverte sans relais, et la page le dit. Le relais doit refuser les adresses privées et locales
  (`denied-peer-ip` de coturn) : sans cela il ouvrirait un chemin vers le réseau de l'hébergeur. Aucun serveur
  STUN public n'est choisi par défaut : cela dirait l'adresse des administrateurs à un tiers.
- **Plus tard** : une connexion permanente (SSE) à la place de la relecture, la reprise d'une liaison coupée
  sans quitter la salle, et, si la salle doit dépasser quatre personnes, un serveur de médias.

