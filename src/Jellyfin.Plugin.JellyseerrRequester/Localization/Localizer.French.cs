using System.Collections.Generic;

namespace Jellyfin.Plugin.JellyseerrRequester.Localization;

/// <content>French texts.</content>
public static partial class Localizer
{
    private static Dictionary<string, string> French => new()
    {
        // Poster badges.
        ["Request"] = "Demander",
        ["Request more"] = "Demander la suite",
        ["Requested"] = "Demandé",
        ["Downloading"] = "Téléchargement",
        ["Downloading {0}%"] = "Téléchargement {0} %",
        ["Queued"] = "En attente",
        ["Paused"] = "En pause",
        ["Searching"] = "Recherche",
        ["Importing"] = "Importation",
        ["Not released"] = "Pas encore sorti",
        ["Not available yet"] = "Pas encore disponible",
        ["Available"] = "Disponible",

        // Downloads.
        ["{0}%"] = "{0} %",
        ["{0} min"] = "{0} min",
        ["{0} h"] = "{0} h",
        ["{0} h {1} min"] = "{0} h {1} min",
        ["{0} days"] = "{0} jours",
        ["{0} · {1}"] = "{0} · {1}",
        ["Not released yet"] = "Pas encore sorti",
        ["Paused · {0}"] = "En pause · {0}",
        ["Waiting for the release on {0:d MMM yyyy}."] = "En attente de la sortie, le {0:d MMM yyyy}.",
        ["Downloaded, being added to the library."] = "Téléchargé, en cours d'ajout à la médiathèque.",
        ["Approved, but not sent to {0}."] = "Approuvé, mais pas envoyé à {0}.",
        ["Approved, but not sent to {0} after {1}."] = "Approuvé, mais toujours pas envoyé à {0} après {1}.",
        ["Nothing in the download queue: {0} hasn't found a release yet."] = "Rien dans la file de téléchargement : {0} n'a pas encore trouvé de version.",
        ["Nothing in the download queue for {1}: {0} hasn't found a release yet."] = "Rien dans la file de téléchargement depuis {1} : {0} n'a pas encore trouvé de version.",
        ["The download failed in {0}."] = "Le téléchargement a échoué dans {0}.",
        ["The download client is unavailable."] = "Le client de téléchargement est indisponible.",
        ["{0} reports a problem with the download (no connections, or it can't be imported)."] = "{0} signale un problème avec le téléchargement (aucune connexion, ou importation impossible).",
        ["Downloaded, but not imported for {0}."] = "Téléchargé, mais pas importé depuis {0}.",
        ["No progress for {0}."] = "Aucune progression depuis {0}.",
        ["No progress for {0}, still at {1}."] = "Aucune progression depuis {0}, toujours à {1}.",
        ["Overdue: it was expected to finish {0} ago."] = "En retard : la fin était prévue il y a {0}.",
        ["Overdue: it was expected to finish {0} ago, and is at {1}."] = "En retard : la fin était prévue il y a {0}, et il en est à {1}.",
        ["The download is paused in the download client."] = "Le téléchargement est en pause dans le client de téléchargement.",
        ["Queued in the download client."] = "En attente dans le client de téléchargement.",
        ["Downloaded, waiting for {0} to import it."] = "Téléchargé, en attente d'importation par {0}.",
        ["Downloading."] = "Téléchargement en cours.",
        ["Downloading, {0}."] = "Téléchargement en cours, {0}.",
        ["Downloading, about {0} left."] = "Téléchargement en cours, encore {0} environ.",
        ["Downloading, {0}, about {1} left."] = "Téléchargement en cours, {0}, encore {1} environ.",

        // Recommendations.
        ["Because you liked {0}"] = "Parce que vous avez aimé {0}",
        ["Because you watched {0}"] = "Parce que vous avez regardé {0}",
        ["Popular right now"] = "Populaire en ce moment",
        ["Downloads"] = "Téléchargements",
        ["Recommended for you"] = "Recommandé pour vous",
        ["Trending"] = "Tendances",
        ["Popular Movies"] = "Films populaires",
        ["Popular TV Shows"] = "Séries populaires",
        ["Not found."] = "Introuvable.",
        ["User not found."] = "Utilisateur introuvable.",
        ["Could not calculate the recommendations of {0}; the previous ones are kept. The Jellyfin log says why."] = "Impossible de calculer les recommandations de {0} ; les précédentes sont conservées. Le journal de Jellyfin en donne la raison.",
        ["{0} recommendations for {1}."] = "{0} recommandations pour {1}.",

        // Seasonal rows.
        ["Movies and shows for Valentine's Day"] = "Films et séries pour la Saint-Valentin",
        ["Easter movies and shows"] = "Films et séries de Pâques",
        ["Spring movies and shows"] = "Films et séries de printemps",
        ["Summer movies and shows"] = "Films et séries d'été",
        ["Halloween movies and shows"] = "Films et séries d'Halloween",
        ["Christmas movies and shows"] = "Films et séries de Noël",
        ["New Year's Eve movies and shows"] = "Films et séries du Nouvel An",

        // Detail pages.
        ["Season {0}"] = "Saison {0}",
        ["{0} episodes."] = "{0} épisodes.",
        ["Not available yet – {0}"] = "Pas encore disponible – {0}",
        ["Requested – {0}"] = "Demandé – {0}",
        ["Requested – waiting for approval"] = "Demandé – en attente d'approbation",
        ["Requested – downloading"] = "Demandé – téléchargement en cours",
        ["Partially available – more seasons can be requested"] = "Disponible en partie – d'autres saisons peuvent être demandées",
        ["Cannot be requested"] = "Ne peut pas être demandé",
        ["Not in your library – available to request"] = "Absent de votre médiathèque – peut être demandé",
        ["Jellyseerr: not available yet. {0} Remove it from your favorites (♥) to cancel it, so it can be requested again."] = "Jellyseerr : pas encore disponible. {0} Retirez-le de vos favoris (♥) pour l'annuler et pouvoir le demander à nouveau.",
        ["Jellyseerr: not available yet. {0} An administrator can remove it so it can be requested again."] = "Jellyseerr : pas encore disponible. {0} Un administrateur peut le retirer pour qu'il puisse être demandé à nouveau.",
        ["Jellyseerr: requested. {0}"] = "Jellyseerr : demandé. {0}",
        ["Jellyseerr: available to request, but {0}"] = "Jellyseerr : peut être demandé, mais {0}",
        ["Jellyseerr: not in your library yet. Add it to your favorites (♥) to request it."] = "Jellyseerr : pas encore dans votre médiathèque. Ajoutez-le à vos favoris (♥) pour le demander.",
        ["Jellyseerr: some seasons are missing. Add the show (or a season) to your favorites (♥) to request them."] = "Jellyseerr : il manque des saisons. Ajoutez la série (ou une saison) à vos favoris (♥) pour les demander.",
        ["Jellyseerr: not in your library yet. Add the show to your favorites (♥) to request every season, or favorite a single season."] = "Jellyseerr : pas encore dans votre médiathèque. Ajoutez la série à vos favoris (♥) pour demander toutes les saisons, ou seulement une saison.",
        ["Jellyseerr: {0}."] = "Jellyseerr : {0}.",

        // Requests.
        ["Request approved."] = "Demande approuvée.",
        ["Request submitted."] = "Demande envoyée.",
        ["Already requested or available."] = "Déjà demandé ou disponible.",
        ["4K requests are disabled."] = "Les demandes en 4K sont désactivées.",
        ["Requesting is turned off for your account. Ask your administrator."] = "Les demandes sont désactivées pour votre compte. Contactez votre administrateur.",
        ["Your Jellyfin account is not linked to a Jellyseerr account."] = "Votre compte Jellyfin n'est pas lié à un compte Jellyseerr.",
        ["Your Jellyfin account is not linked to a Jellyseerr account. Ask your administrator to import it in Jellyseerr (Users → Import Jellyfin Users)."] = "Votre compte Jellyfin n'est pas lié à un compte Jellyseerr. Demandez à votre administrateur de l'importer dans Jellyseerr (Utilisateurs → Importer des utilisateurs Jellyfin).",
        ["This title has no age rating, so it can't be requested from a child account. Ask a parent."] = "Ce titre n'a pas de classification par âge : il ne peut pas être demandé depuis un compte enfant. Demande à un parent.",
        ["This title is rated {0} (ages {1}+). Your account can request titles for ages {2} and under. Ask a parent."] = "Ce titre est classé {0} ({1} ans et plus). Ton compte peut demander des titres jusqu'à {2} ans. Demande à un parent.",

        // Removing downloads.
        ["Removing downloads needs the Manage Requests permission in Jellyseerr. Ask your administrator."] = "Retirer un téléchargement nécessite l'autorisation de gérer les demandes dans Jellyseerr. Contactez votre administrateur.",
        ["Nothing to remove: this title hasn't been requested."] = "Rien à retirer : ce titre n'a pas été demandé.",
        ["This title is already available, there's no download to remove."] = "Ce titre est déjà disponible, il n'y a pas de téléchargement à retirer.",
        ["There's no open request to cancel for this show."] = "Il n'y a aucune demande en cours à annuler pour cette série.",
        ["Cancelled 1 request. Seasons already available are kept."] = "1 demande annulée. Les saisons déjà disponibles sont conservées.",
        ["Cancelled {0} requests. Seasons already available are kept."] = "{0} demandes annulées. Les saisons déjà disponibles sont conservées.",
        ["Removed from {0} and {1}. It can be requested again."] = "Retiré de {0} et de {1}. Il peut être demandé à nouveau.",
        ["Removed from {1}. It can be requested again; check {0} if it's still there."] = "Retiré de {1}. Il peut être demandé à nouveau ; vérifiez s'il est encore dans {0}.",

        // Errors.
        ["Unknown list."] = "Liste inconnue.",
        ["Could not identify the Jellyfin user."] = "Impossible d'identifier l'utilisateur Jellyfin.",
        ["Movie not found."] = "Film introuvable.",
        ["Series not found."] = "Série introuvable.",
        ["Season not found."] = "Saison introuvable.",
        ["Invalid media type."] = "Type de média incorrect.",
        ["Invalid media type or id."] = "Type de média ou identifiant incorrect.",
        ["Jellyseerr is not configured."] = "Jellyseerr n'est pas configuré.",
        ["Jellyseerr is not configured. Set the URL and API key in the plugin settings."] = "Jellyseerr n'est pas configuré. Renseignez l'URL et la clé API dans les paramètres du plugin.",
        ["Jellyseerr rejected the API key. Check the plugin settings."] = "Jellyseerr a refusé la clé API. Vérifiez les paramètres du plugin.",
        ["Could not reach Jellyseerr: {0}"] = "Impossible de joindre Jellyseerr : {0}",
        ["Jellyseerr returned an invalid response. Check the configured URL."] = "La réponse de Jellyseerr est incorrecte. Vérifiez l'URL configurée.",
        ["Connected to {0} {1} as {2}."] = "Connecté à {0} {1} en tant que {2}."
    };
}
