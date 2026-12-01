// LocalizationManager.cs - English / French UI text.
// English is the source language: every UI string is written in English, and Tr() swaps known English
// phrases for French (whole words only, longest phrase first). So rich-text markup and composed readouts
// ("ALT 500.9 km   SUN SUNLIT") translate without per-string keys.
//   Static labels:  add LocalizedText to the Text (the builder does this).
//   Code-set text:  text.text = LocalizationManager.Tr(english);
//   Switch:         LocalizationManager.SetLanguage("fr") / LanguageToggle on a UI Toggle.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Eosat
{
    public static class LocalizationManager
    {
        public const string English = "en", French = "fr";
        const string PrefKey = "eosat.language";

        static string language;
        public static string Language => language ??= Load();
        public static bool IsFrench => Language == French;
        /// <summary>Raised after the language changes; LocalizedText and code-driven readouts refresh on it.</summary>
        public static event Action LanguageChanged;

        // English phrase -> French. Matching is whole-word, so "ON" never hits "CONNECTION".
        static readonly Dictionary<string, string> Fr = new Dictionary<string, string>
        {
            // Screens / titles
            ["CONNECTION"] = "CONNEXION", ["CONNECTIONS"] = "CONNEXIONS", ["Connections"] = "Connexions",
            ["FLIGHT MAP"] = "CARTE DE VOL", ["ground track"] = "trace au sol",
            ["TELEMETRY DATA"] = "DONNÉES DE TÉLÉMÉTRIE", ["SATELLITE DATA"] = "DONNÉES SATELLITE",
            ["DATA TABLE"] = "TABLEAU DE DONNÉES", ["telemetry"] = "télémétrie", ["live values, 1 Hz"] = "valeurs en direct, 1 Hz",
            ["VR CONTROLS"] = "COMMANDES RV", ["MR CONTROLS"] = "COMMANDES RM",
            // Toggles / rows
            ["Data Overlay"] = "Superposition des données", ["Deploy Antenna"] = "Déployer l'antenne",
            ["Deploy Solar Panels"] = "Déployer les panneaux solaires", ["Deploy Solar Panel"] = "Déployer le panneau solaire",
            ["Antenna"] = "Antenne", ["Solar Panels"] = "Panneaux solaires", ["Solar Panel"] = "Panneau solaire",
            ["MR / VR View"] = "Vue RM / RV", ["FRANÇAIS"] = "FRANÇAIS", ["source, IP address"] = "source, adresse IP",
            ["ON"] = "ACTIVÉ", ["OFF"] = "DÉSACTIVÉ",
            ["DEPLOYED"] = "DÉPLOYÉ", ["DEPLOYING"] = "DÉPLOIEMENT", ["STOWED"] = "REPLIÉ", ["STOWING"] = "REPLIEMENT",
            ["MANUAL"] = "MANUEL", ["JAMMED"] = "BLOQUÉ",
            ["MR TABLETOP"] = "TABLE RM", ["VR ORBIT"] = "ORBITE RV", ["no passthrough (grey)"] = "pas de vue réelle (gris)",
            ["A / X recentre"] = "A / X recentrer", ["R stick orbit, L stick zoom"] = "stick D orbite, stick G zoom",
            // Connection
            ["Simulated (local)"] = "Simulé (local)", ["SET IP"] = "DÉFINIR IP", ["CLEAR"] = "EFFACER",
            ["CONNECTED"] = "CONNECTÉ", ["CONNECTING"] = "CONNEXION EN COURS", ["WAITING"] = "EN ATTENTE",
            ["Retrying every 2 s"] = "Nouvel essai toutes les 2 s", ["Built-in simulator / client replay"] = "Simulateur intégré / rejeu client",
            ["Socket open - waiting for first frame"] = "Socket ouvert - en attente de la première trame",
            ["good"] = "valides", ["rejected"] = "rejetées",
            ["Simulator IP address"] = "Adresse IP du simulateur", ["type, or use the keypad"] = "tapez, ou utilisez le pavé",
            ["TCP and WebSocket both use this address."] = "TCP et WebSocket utilisent tous deux cette adresse.",
            // Readouts
            ["Waiting for telemetry"] = "En attente de télémétrie", ["SUNLIT"] = "ENSOLEILLÉ", ["ECLIPSE"] = "ÉCLIPSE",
            ["NO CONTACT"] = "AUCUN CONTACT", ["POINT"] = "POINTAGE", ["SUN"] = "SOLEIL",
            ["ANTENNA"] = "ANTENNE", ["WINGS"] = "AILES", ["PANEL"] = "PANNEAU", ["LINK"] = "LIAISON", ["since data"] = "depuis les données",
            // Data states / prediction
            ["PREDICTION MODE"] = "MODE PRÉDICTION", ["LIVE"] = "EN DIRECT", ["DELAYED"] = "RETARDÉ", ["GHOST"] = "FANTÔME", ["LOST"] = "PERDU",
            ["Telemetry lost"] = "Télémétrie perdue", ["s ago"] = "s",
            ["Showing <b>predicted</b> position from the last known orbit and spin"] = "Position <b>prédite</b> d'après la dernière orbite et rotation connues",
            ["Prediction limit reached - position <b>frozen</b> at the last estimate"] = "Limite de prédiction atteinte - position <b>figée</b> à la dernière estimation",
            ["Smooth 3 s re-join when data returns - reconnects automatically"] = "Retour en douceur (3 s) au retour des données - reconnexion automatique",
            // Loading
            ["BUFFERING TELEMETRY"] = "MISE EN MÉMOIRE DE LA TÉLÉMÉTRIE",
            ["Collecting 60 s of telemetry before the simulation starts"] = "Collecte de 60 s de télémétrie avant le début de la simulation",
            ["frames cached"] = "trames en mémoire", ["remaining"] = "restantes", ["No data yet"] = "Pas encore de données",
            // Data table keys
            ["Status"] = "État", ["Host"] = "Hôte", ["Packets"] = "Paquets", ["Rate"] = "Débit",
            ["Data state"] = "État des données", ["Last error"] = "Dernière erreur", ["Last reject"] = "Dernier rejet",
            ["Sim time"] = "Heure simulée", ["Position ECI"] = "Position ECI",
            ["Eclipse"] = "Éclipse", ["Pointing"] = "Pointage", ["Ground station"] = "Station sol",
            ["Antenna deploy"] = "Déploiement antenne", ["Buffer"] = "Mémoire tampon",
            ["none"] = "aucune", ["yes"] = "oui", ["no"] = "non",   // single words last: full phrases above always win
            // Guides
            ["RIGHT STICK"] = "STICK DROIT", ["LEFT STICK"] = "STICK GAUCHE", ["TRIGGER"] = "GÂCHETTE", ["LEFT WRIST"] = "POIGNET GAUCHE",
            ["orbit the target - full 360°"] = "orbiter autour de la cible - 360°", ["up / down = zoom"] = "haut / bas = zoom",
            ["recentre on the target"] = "recentrer sur la cible", ["switch MR tabletop / VR orbit"] = "basculer table RM / orbite RV",
            ["iPad: telemetry, deploy, connections"] = "iPad : télémétrie, déploiement, connexions",
            ["grab the globe to spin it"] = "saisir le globe pour le faire tourner",
            ["point at a grab bar, then push / pull"] = "viser une barre de saisie, puis pousser / tirer",
            ["recentre the layout"] = "recentrer la disposition", ["GRIP"] = "POIGNÉE",
            ["Tilt the controller down to show this guide"] = "Inclinez la manette vers le bas pour afficher ce guide",
            ["CAMERA TARGET"] = "CIBLE CAMÉRA", ["FOLLOW EARTH"] = "SUIVRE LA TERRE", ["FOLLOW SATELLITE"] = "SUIVRE LE SATELLITE",
            ["Press to follow the satellite."] = "Appuyez pour suivre le satellite.",
            ["position only - it spins, you stay steady. Press for Earth."] = "position seulement - il tourne, vous restez stable. Appuyez pour la Terre.",
            // Commands / deployables
            ["DEPLOY"] = "DÉPLOYER", ["Flight Commander approval"] = "approbation du commandant de vol",
            ["PANEL A"] = "PANNEAU A", ["PANEL B"] = "PANNEAU B", ["PANELS A + B"] = "PANNEAUX A + B",
            ["DEPLOY PANEL A"] = "DÉPLOYER PANNEAU A", ["DEPLOY PANEL B"] = "DÉPLOYER PANNEAU B",
            ["DEPLOY PANELS A & B"] = "DÉPLOYER PANNEAUX A ET B", ["DEPLOY ANTENNA"] = "DÉPLOYER L'ANTENNE",
            ["QUEUED TO FLIGHT COMMANDER"] = "EN ATTENTE DU COMMANDANT DE VOL",
            ["queued to the Flight Commander"] = "en attente du commandant de vol",
            ["executed - telemetry confirms"] = "exécutée - confirmée par la télémétrie",
            ["command link down - not sent"] = "liaison de commande coupée - non envoyée", ["sent on 8104"] = "envoyée sur 8104",
            ["STUCK"] = "COINCÉ", ["Panel A"] = "Panneau A", ["Panel B"] = "Panneau B",
            // Live readout / data table
            ["LAT"] = "LAT", ["LON"] = "LON", ["BATT"] = "BATT", ["TEMP"] = "TEMP", ["NO DATA"] = "AUCUNE DONNÉE",
            ["CMD"] = "CMD", ["UP"] = "ACTIVE", ["DOWN"] = "COUPÉE",
            ["Battery"] = "Batterie", ["Temperature"] = "Température", ["Bus voltage"] = "Tension du bus",
            ["Power gen / use"] = "Puissance prod. / cons.", ["Load shed"] = "Délestage", ["Altitude"] = "Altitude",
            ["Lat / Lon"] = "Lat / Lon", ["Data loss"] = "Perte de données", ["dropouts"] = "pertes",
            ["no data on 8103"] = "aucune donnée sur 8103", ["Power 8103"] = "Puissance 8103", ["Commands 8104"] = "Commandes 8104",
            ["no commands or anomalies"] = "aucune commande ni anomalie",
            ["Address set"] = "Adresse définie", ["Now press TCP or WS."] = "Appuyez ensuite sur TCP ou WS.",
            ["Simulator address: IP, IP/path or wss:// URL"] = "Adresse du simulateur : IP, IP/chemin ou URL wss://",
            ["Live 8101, power 8103 and commands 8104 all use this address."] = "Direct 8101, puissance 8103 et commandes 8104 utilisent cette adresse.",
            ["OPS SERVER"] = "SERVEUR OPS",
            // Flight map
            ["TIME"] = "HEURE", ["NEXT PASSES"] = "PROCHAINS PASSAGES", ["BUDGETS"] = "BILANS", ["NEXT ORBIT"] = "PROCHAINE ORBITE",
            ["NEXT 24 H"] = "PROCHAINES 24 H", ["CONTACTS"] = "CONTACTS", ["ACTIVITIES"] = "ACTIVITÉS",
            ["STATION"] = "STATION", ["MAX EL"] = "ÉL MAX", ["IN CONTACT"] = "EN CONTACT",
            ["no activity plan (no MCS URL configured)"] = "aucun plan d'activités (aucune URL MCS configurée)",
            ["no MCS URL configured"] = "aucune URL MCS configurée", ["no data"] = "aucune donnée",
            // Replay / viewpoints / axes
            ["REPLAY"] = "REJEU", ["PLAY"] = "LECTURE", ["PAUSE"] = "PAUSE", ["SPEED"] = "VITESSE",
            ["from live"] = "du direct", ["all telemetry, scroll with the stick"] = "toute la télémétrie, défilement au stick",
            ["scrub the session log"] = "parcourir le journal de session",
            ["VIEWPOINT"] = "POINT DE VUE", ["FREE"] = "LIBRE", ["EARTH"] = "TERRE", ["NADIR"] = "NADIR",
            ["TUMBLE LOCK"] = "VERROU DE CULBUTE", ["spacecraft-fixed views off while it spins fast"] = "vues liées au satellite désactivées pendant la rotation rapide",
            ["free orbit (left stick)"] = "orbite libre (stick gauche)", ["Quaternion axes"] = "Axes du quaternion",
            ["shown by default"] = "affichés par défaut", ["source, address"] = "source, adresse",
            ["L stick orbit, R stick zoom"] = "stick G orbite, stick D zoom",
            ["orbit the spacecraft - full 360°"] = "orbiter autour du satellite - 360°",
            ["sticks move between buttons"] = "les sticks naviguent entre les boutons",
            // Comfort update: Simulation Mode, controls pop-up, replay window
            ["Simulation Mode"] = "Mode simulation", ["SIMULATION MODE"] = "MODE SIMULATION",
            ["local preview - nothing is sent to the Flight Commander"] = "aperçu local - rien n'est envoyé au commandant de vol",
            ["Controls"] = "Commandes", ["guide in front of you"] = "guide devant vous", ["pop-up window"] = "fenêtre flottante",
            ["grab the bar to move, stick scrolls"] = "saisir la barre pour déplacer, le stick fait défiler",
            ["iPad: deploy, viewpoints, axes, replay, this guide"] = "iPad : déploiement, points de vue, axes, rejeu, ce guide",

            // ---- Nov 29 fix pass: full phrases so short words ("ON", "no", "PANEL", "dropouts") never leave Franglais ----
            // Status pill / provenance (shared by every screen)
            ["LIVE OPS"] = "OPS EN DIRECT", ["LIVE TCP"] = "TCP EN DIRECT", ["LOCAL SAMPLE REPLAY"] = "REJEU DU FICHIER LOCAL",
            ["SYNTHETIC SIM"] = "SIMULATION SYNTHÉTIQUE", ["USER REPLAY"] = "REJEU UTILISATEUR", ["SIM REPLAY"] = "REJEU SIM",
            ["SIGNAL LOST"] = "SIGNAL PERDU", ["PREDICTED"] = "PRÉDIT", ["Predicted"] = "Prédit", ["WAITING FOR DATA"] = "EN ATTENTE DE DONNÉES",
            ["session log"] = "journal de session", ["SimulatedSpacecraft (built-in)"] = "SimulatedSpacecraft (intégré)",
            ["Last data:"] = "Dernières données :", ["Last data"] = "Dernières données", ["Source:"] = "Source :", ["Endpoint"] = "Point d'accès",
            ["CONNECTED (RECEIVING)"] = "CONNECTÉ (RÉCEPTION)", ["SOCKET OPEN (NO DATA)"] = "SOCKET OUVERT (AUCUNE DONNÉE)",
            ["DISCONNECTED"] = "DÉCONNECTÉ", ["SIM"] = "SIM",
            ["POWER (8103): NO STREAM"] = "PUISSANCE (8103) : AUCUN FLUX", ["LOAD SHED"] = "DÉLESTAGE",
            ["GEN"] = "PROD", ["USE"] = "CONS", ["BUS"] = "BUS",
            ["SOLAR PANEL"] = "PANNEAU SOLAIRE", ["Solar panel"] = "Panneau solaire", ["Roll"] = "Roulis", ["Pitch"] = "Tangage", ["Yaw"] = "Lacet",
            ["Spin"] = "Rotation", ["SUNLIGHT"] = "ENSOLEILLÉ",
            // Pass 2: status prefixes, replay speed, controller callouts (ControllerButtonCallouts)
            ["Panels"] = "Panneaux", ["on controllers"] = "sur les manettes", ["right of tablet"] = "à droite de la tablette",
            ["THUMBSTICK"] = "JOYSTICK",
            ["Laser click UI · Drag panel border · Laser-spin globe"] = "Clic laser sur l'interface · Glisser le bord d'un écran · Tourner le globe au laser",
            ["Near-hand grab globe (spin) or panel border"] = "Saisie de près : globe (rotation) ou bord d'un écran",
            // Pass 4: short controller callouts + recenter buttons
            ["Click / Drag / Spin"] = "Clic / Glisser / Tourner",
            ["Hand Grab"] = "Saisie à la main",
            ["Click: Passthrough"] = "Clic : Transparence",
            ["Click UI"] = "Clic interface",
            ["MR ↔ VR"] = "RM ↔ RV",
            ["VR ↔ MR"] = "RV ↔ RM",
            ["Orbit 360°"] = "Orbite 360°",
            ["Zoom"] = "Zoomer",
            ["Recenter / Click"] = "Recentrer / Clic",
            ["iPad"] = "Tablette",
            ["RECENTER VIEW"] = "RECENTRER LA VUE",
            ["RECENTER"] = "RECENTRER",
            ["full tablet view"] = "vue plein écran",
            // Pass 5: VR Controls Guide above the iPad
            ["above tablet"] = "au-dessus de la tablette", ["LEFT"] = "GAUCHE", ["RIGHT"] = "DROITE", ["STICK"] = "JOYSTICK",
            // Pass 6: "Switch Scene" naming (status lines translate phrase by phrase: SCENE name + existing hint keys)
            ["Switch Scene"] = "Changer de scène", ["TABLETOP SCENE"] = "SCÈNE TABLE", ["ORBIT SCENE"] = "SCÈNE ORBITE",
            ["Point the laser and pull the trigger. B / Y switches scenes later."] = "Pointez le laser et appuyez sur la gâchette. B / Y change de scène ensuite.",
            ["Click: Passthrough / Space · On UI: navigate / scroll · Dragging: push / pull"] =
                "Clic : Transparence / Espace · Sur l'interface : naviguer / défiler · Déplacement : éloigner / rapprocher",
            ["On UI: navigate / edit IP / scroll Replay · Dragging panel: up / down pushes / pulls depth"] =
                "Sur l'interface : naviguer / modifier l'IP / défiler le rejeu · En déplaçant un écran : haut / bas = éloigner / rapprocher",
            ["Click highlighted UI button (when hovering a panel)"] = "Cliquer le bouton en surbrillance (en visant un écran)",
            ["Switch MR tabletop / VR orbit"] = "Basculer table RM / orbite RV",
            ["Orbit target (full 360°)"] = "Orbiter autour de la cible (360°)", ["Zoom in / out (up / down)"] = "Zoom avant / arrière (haut / bas)",
            ["Laser click on iPad / Replay / UI"] = "Clic laser sur l'iPad / le rejeu / l'interface",
            ["Recenter view (on panel: click UI)"] = "Recentrer la vue (sur un écran : cliquer)",
            ["Switch VR orbit / MR tabletop"] = "Basculer orbite RV / table RM", ["Look at left wrist for iPad"] = "Regarder le poignet gauche pour l'iPad",
            // Catch system reasons (TelemetryHub.DegradedReason)
            ["no telemetry for"] = "aucune télémétrie depuis", ["dropouts in"] = "pertes dans", ["of the last"] = "des dernières",
            ["feed at"] = "flux à", ["below"] = "sous", ["Catch system"] = "Système de rattrapage",
            ["CLIENT DATA REPLAY"] = "REJEU DES DONNÉES CLIENT",
            // Attitude labels / 3D markers
            ["X ROLL"] = "X ROULIS", ["Y PITCH"] = "Y TANGAGE", ["Z YAW / NADIR"] = "Z LACET / NADIR", ["Z YAW"] = "Z LACET",
            ["PAYLOAD (+Z)"] = "CHARGE UTILE (+Z)", ["ZENITH (-Z)"] = "ZÉNITH (-Z)", ["panel stowed"] = "panneau replié",
            ["Z ECI (North)"] = "Z ECI (Nord)", ["Direction of travel"] = "Direction de vol", ["rel. Earth"] = "rel. Terre",
            ["inertial"] = "inertiel", ["Spinning"] = "Rotation", ["Waiting for telemetry..."] = "En attente de télémétrie...",
            ["Body axes"] = "Axes du satellite",
            // Controls / hints
            ["RAY ON A PANEL"] = "RAYON SUR UN PANNEAU", ["Replay"] = "Rejeu", ["MR / VR"] = "RM / RV", ["DEL"] = "SUPPR",
            ["beside tablet"] = "à côté de la tablette", ["Status HUD"] = "Affichage d'état", ["top-left of view"] = "en haut à gauche de la vue", ["EOSAT-1 STATUS"] = "ÉTAT EOSAT-1", ["point at a screen's border, then drag it anywhere"] = "viser le bord d'un écran, puis le déplacer n'importe où",
            ["STICK UP / DOWN"] = "STICK HAUT / BAS", ["while dragging: push / pull the screen"] = "pendant le déplacement : pousser / tirer l'écran",
            ["no passthrough (space backdrop)"] = "pas de vue réelle (fond spatial)",
            ["MR TABLETOP  |  grab the globe to spin it"] = "TABLE RM  |  saisir le globe pour le faire tourner",
            ["VR ORBIT  |  L stick orbit, R stick zoom"] = "ORBITE RV  |  stick G orbite, stick D zoom",
            ["RECENTER TABLETOP"] = "RECENTRER LA TABLE", ["Recenter tabletop"] = "Recentrer la table",
            // Viewpoints
            ["View:"] = "Vue :", ["Earth-up, looking at Earth"] = "Terre en haut, vers la Terre", ["Earth-up, looking at the Sun"] = "Terre en haut, vers le Soleil",
            ["spacecraft-fixed, nadir"] = "lié au satellite, nadir", ["spacecraft-fixed, solar panel"] = "lié au satellite, panneau solaire",
            ["free orbit"] = "orbite libre",
            // Flight map
            ["from the observed orbit rate"] = "d'après la vitesse orbitale observée", ["Training"] = "Entraînement",
            ["In contact: LOS in"] = "En contact : perte du signal dans", ["Next AOS in"] = "Prochaine acquisition dans",
            ["No pass in 24 h"] = "Aucun passage en 24 h", ["Max el"] = "Él max", ["In contact"] = "En contact",
            ["Elevation"] = "Élévation", ["Range"] = "Distance", ["Power: SoC"] = "Batterie :", ["Data: peak fill"] = "Données : remplissage max",
            ["Pass fit:"] = "Ajustement passage :", ["SoC at eclipse exit:"] = "Charge fin d'éclipse :",
            ["power stream 8103 live"] = "flux de puissance 8103 en direct", ["no power stream (8103)"] = "aucun flux de puissance (8103)",
            // Data table keys / values
            ["Source"] = "Source", ["Simulated"] = "Simulé", ["Smoothing buffer"] = "Tampon de lissage", ["frames"] = "trames",
            ["dup"] = "doublons", ["power"] = "puissance", ["commands"] = "commandes", ["Phase"] = "Phase", ["Power"] = "Puissance",
            ["Panel A / B power"] = "Puissance panneaux A / B", ["Log"] = "Journal", ["No TelemetryHub"] = "Aucun TelemetryHub",
            // Connection screen
            ["SIMULATION (local)"] = "SIMULATION (locale)", ["e.g. 8.232.20.196/VR"] = "ex. 8.232.20.196/VR", ["IP or IP/VR"] = "IP ou IP/VR",
            // Start Menu (Pass 3)
            ["Mission Operations XR"] = "Opérations de mission XR", ["DATA SOURCE"] = "SOURCE DE DONNÉES", ["OPS LIVE"] = "OPS EN DIRECT",
            ["START TABLETOP (MR)"] = "LANCER LA TABLE (RM)", ["START ORBIT (VR)"] = "LANCER L'ORBITE (RV)",
            ["Point the laser and pull the trigger. B / Y switches mode later."] = "Pointez le laser et appuyez sur la gâchette. B / Y change de mode ensuite.",
            ["Click UI / Drag Border or Globe Ring / Spin Globe"] = "Cliquer l'interface / Glisser un bord ou l'anneau du globe / Tourner le globe",
            // Pass 7: power meter (channel 2)
            ["POWER"] = "PUISSANCE", ["NO STREAM"] = "AUCUN FLUX", ["CHG"] = "CHARGE", ["STR"] = "CHAÎNE",
            ["Battery"] = "Batterie", ["Gen"] = "Prod", ["Use"] = "Cons", ["Bus"] = "Bus", ["Temp"] = "Temp", ["Wings"] = "Ailes",
            ["Load Shed Stage"] = "Délestage niveau", ["no power stream"] = "aucun flux de puissance",
            // Pass 7: requests to the flight director (channel 3)
            ["PENDING"] = "EN ATTENTE", ["SENT"] = "ENVOYÉE", ["DECLINED"] = "REFUSÉE", ["REJECTED"] = "REJETÉE", ["EXPIRED"] = "EXPIRÉE",
            ["flight director deciding"] = "le directeur de vol décide", ["waiting for telemetry"] = "en attente de la télémétrie",
            ["requests link down - not sent"] = "liaison des demandes coupée - non envoyée",
            ["DEPLOY  (Flight Director approval)"] = "DÉPLOYER  (accord du directeur de vol)",
            // Pass 7: data table
            ["Power ch.2"] = "Puissance can. 2", ["Requests ch.3"] = "Demandes can. 3", ["Charging"] = "En charge", ["Discharging"] = "En décharge",
            ["Wing A / B power"] = "Puissance ailes A / B", ["Strings A / B"] = "Chaînes A / B", ["Load shed stage"] = "Niveau de délestage",
            ["Lat / Lon / Alt"] = "Lat / Lon / Alt", ["Bus / Temp"] = "Bus / Temp", ["Gen / Use / Net"] = "Prod / Cons / Net",
            // Pass 7: iPad and screens
            ["FOLLOW: SATELLITE"] = "SUIVRE : SATELLITE", ["FOLLOW: EARTH"] = "SUIVRE : TERRE",
            ["Tap for Earth"] = "Toucher pour la Terre", ["Tap for Satellite"] = "Toucher pour le satellite",
            ["Orbit scene"] = "Scène orbite", ["Tabletop (Passthrough)"] = "Table (passthrough)", ["Tabletop (Space)"] = "Table (espace)",
            ["Source & IP"] = "Source et IP", ["Above iPad"] = "Au-dessus de l'iPad", ["Full view"] = "Plein écran", ["Visible"] = "Affichés",
            ["Free orbit"] = "Orbite libre", ["Earth-up"] = "Terre en haut", ["Sun view"] = "Vue Soleil", ["Nadir"] = "Nadir",
            ["body views off"] = "vues satellite désactivées",
            ["Orbit"] = "Orbite", ["Switch"] = "Changer", ["Recenter"] = "Recentrer", ["TRIG"] = "GÂCHETTE", ["Click"] = "Cliquer",
            ["Set:"] = "Définie :", ["press TCP or WS"] = "appuyez sur TCP ou WS",
            ["State, power and requests all use this address."] = "État, puissance et demandes utilisent cette adresse.",
            ["e.g. 8.232.20.196/vr"] = "ex. 8.232.20.196/vr",
            // Pass 8: TCP only (8100 state / 8102 power / 8104 requests)
            ["TCP 8100 / 8102"] = "TCP 8100 / 8102",
            ["Simulator IP address (TCP 8100 / 8102 / 8104)"] = "Adresse IP du simulateur (TCP 8100 / 8102 / 8104)",
            ["State 8100, power 8102 and requests 8104 use this IP."] = "État 8100, puissance 8102 et demandes 8104 utilisent cette IP.",
            ["e.g. 192.168.1.20"] = "ex. 192.168.1.20",
            ["press TCP"] = "appuyez sur TCP", ["reconnecting"] = "reconnexion",
            ["TCP only: type an IP such as 192.168.1.20"] = "TCP seulement : tapez une IP comme 192.168.1.20",
            ["Port must be 8100 or 8102 (TCP)"] = "Le port doit être 8100 ou 8102 (TCP)",
            ["Port must be a number"] = "Le port doit être un nombre", ["Type an IP address first"] = "Tapez d'abord une adresse IP",
            ["Not a valid IP address or host name"] = "Adresse IP ou nom d'hôte invalide", ["Each IP number must be 0-255"] = "Chaque nombre de l'IP doit être 0-255",
        };

        static Regex phrase;
        static Regex Phrase => phrase ??= new Regex(
            "(?<![A-Za-zÀ-ÿ])(?:" + string.Join("|", Fr.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape)) + ")(?![A-Za-zÀ-ÿ])");

        /// <summary>English source text in the current language.</summary>
        public static string Tr(string english) =>
            !IsFrench || string.IsNullOrEmpty(english) ? english : Phrase.Replace(english, m => Fr[m.Value]);

        public static void SetLanguage(string lang)
        {
            lang = lang == French ? French : English;
            if (lang == Language) return;
            language = lang;
            PlayerPrefs.SetString(PrefKey, lang);
            LanguageChanged?.Invoke();
        }

        public static void SetFrench(bool french) => SetLanguage(french ? French : English);

        static string Load() => PlayerPrefs.GetString(PrefKey, English) == French ? French : English;
    }
}
