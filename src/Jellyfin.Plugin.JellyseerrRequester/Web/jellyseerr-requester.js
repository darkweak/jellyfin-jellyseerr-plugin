/*
 * Jellyseerr Requester - Jellyfin web client integration.
 * Jellyseerr titles are added to search results by the server, so they work in every client
 * (requesting there = adding to favorites). In Jellyfin web, this script also adds a "Request"
 * button with a season picker to their detail pages, and rows to the home page: Downloads (progress,
 * Remove), seasonal rows (Christmas, Halloween…), Recommended for you, Trending and Popular.
 * Works the same with Jellyseerr and Seerr (same API).
 */
(function () {
    'use strict';

    if (window.__jellyseerrRequesterLoaded) {
        return;
    }
    window.__jellyseerrRequesterLoaded = true;

    var POSTER_BASE = 'https://image.tmdb.org/t/p/w300';
    var BACKDROP_BASE = 'https://image.tmdb.org/t/p/w780';
    var BUTTON_ID = 'jsr-request-button';
    // Virtual item ids: 4a535252-KKKK-SSSS-5345-4552TTTTTTTT (K kind, S season, T TMDB id); see VirtualId.cs.
    var VIRTUAL_ID = /^4a535252([0-9a-f]{4})([0-9a-f]{4})53454552([0-9a-f]{8})$/i;

    var STATUS = { UNKNOWN: 1, PENDING: 2, PROCESSING: 3, PARTIAL: 4, AVAILABLE: 5, BLACKLISTED: 6, DELETED: 7 };
    // Same wording as the poster badges (PosterRenderer.cs).
    var STATUS_LABEL = {
        2: 'Requested',
        3: 'Downloading',
        4: 'Partly available',
        5: 'Available',
        6: 'Blocked'
    };
    // Download states (DownloadDto.State): same names and colors as the poster badges (PosterBadge.cs).
    var DOWNLOAD_STATES = {
        downloading: { label: 'Downloading', icon: 'arrow_downward', tone: 'active' },
        queued: { label: 'Queued', icon: 'format_list_bulleted', tone: 'idle' },
        paused: { label: 'Paused', icon: 'pause', tone: 'idle' },
        missing: { label: 'Searching', icon: 'search', tone: 'idle' },
        importing: { label: 'Importing', icon: 'save_alt', tone: 'importing' },
        waiting: { label: 'Not released', icon: 'event', tone: 'idle' },
        // Stuck, or nothing found for long: what to do about it is in its details.
        stalled: { label: 'Not available yet', icon: 'hourglass_empty', tone: 'idle' }
    };
    // Label of the disabled Request button when the title can't be requested.
    var DONE_LABEL = {
        2: 'Already requested',
        3: 'Downloading',
        4: 'Partly available',
        5: 'Already available',
        6: 'Can\'t be requested'
    };

    var state = {
        language: null,
        config: null,
        configUserId: null,
        configPromise: null,
        requestable: {},
        discover: null,
        discoverAt: 0,
        discoverPromise: null,
        downloads: null,
        downloadsAt: 0,
        downloadsPromise: null,
        recommendations: null,
        recommendationsAt: 0,
        recommendationsPromise: null,
        seasonal: null,
        seasonalAt: 0,
        seasonalPromise: null,
        // The open dialog's download panel: { mediaType, tmdbId, update(title) }.
        dialog: null,
        // Last live refresh of the Downloads row and of the title being looked at.
        live: { row: { at: 0, busy: false, failures: 0 }, title: { at: 0, busy: false, failures: 0 } }
    };
    var DOWNLOADS_TTL = 60 * 1000;
    // Short: they change after each title watched.
    var RECOMMENDATIONS_TTL = 60 * 1000;

    var DISCOVER_ROWS = [
        { list: 'trending', title: 'Trending' },
        { list: 'movies', title: 'Popular Movies' },
        { list: 'tv', title: 'Popular TV Shows' }
    ];
    var DISCOVER_TTL = 5 * 60 * 1000;

    // A row that couldn't be loaded is tried again soon, rather than staying away for as long as a loaded one is kept.
    var RETRY_AFTER = 5 * 1000;

    // ---------------------------------------------------------------- language

    // Texts are written in English in the code; French has their translations. Jellyfin web says which language
    // it's displayed in on <html lang>; the server is told with a cookie, for what it writes itself (see Localizer.cs).
    var FRENCH = {
        // Same wording as the poster badges (Localizer.French.cs).
        'Request': 'Demander',
        'Requested': 'Demandé',
        'Downloading': 'Téléchar\u00adgement', // Can break there on narrow cards.
        'Partly available': 'Disponible en partie',
        'Available': 'Disponible',
        'Blocked': 'Bloqué',
        'Queued': 'En attente',
        'Paused': 'En pause',
        'Searching': 'Recherche',
        'Importing': 'Importation',
        'Not released': 'Pas encore sorti',
        'Not available yet': 'Pas encore disponible',
        'Already requested': 'Déjà demandé',
        'Already available': 'Déjà disponible',
        'Can\'t be requested': 'Ne peut pas être demandé',

        // Home page rows.
        'Trending': 'Tendances',
        'Popular Movies': 'Films populaires',
        'Popular TV Shows': 'Séries populaires',
        'Recommended for you': 'Recommandé pour vous',
        'Downloads': 'Téléchargements',
        'Downloads · {0} not available yet': 'Téléchargements · pas encore disponibles : {0}',
        'Open in {0}': 'Ouvrir dans {0}',
        'Scroll left': 'Défiler vers la gauche',
        'Scroll right': 'Défiler vers la droite',
        'In your library': 'Dans votre médiathèque',
        '{0}, in your library': '{0}, dans votre médiathèque',
        '{0}, from {1}': '{0}, depuis {1}',
        'Requested by {0}.': 'Demandé par {0}.',

        // Download progress.
        '{0}%': '{0} %',
        '{0} s': '{0} s',
        '{0} min': '{0} min',
        '{0} min {1} s': '{0} min {1} s',
        '{0} h': '{0} h',
        '{0} h {1} min': '{0} h {1} min',
        '{0} days': '{0} jours',
        '{0} left': 'encore {0}',
        'for {0}': 'depuis {0}',
        'Requested {0} ago': 'Demandé il y a {0}',
        '{0} of {1}': '{0} sur {1}',
        'B': 'o', 'KB': 'Ko', 'MB': 'Mo', 'GB': 'Go', 'TB': 'To',
        'Searching for a release': 'Recherche d\'une version',
        'Download finished. It\'s now in the library.': 'Téléchargement terminé. Le titre est maintenant dans la médiathèque.',
        'This download is no longer in progress.': 'Ce téléchargement n\'est plus en cours.',

        // Removing downloads.
        'Remove download': 'Retirer le téléchargement',
        'Cancel requests': 'Annuler les demandes',
        'Removes it from {0} and {1}, so it can be requested again.': 'Le retire de {0} et de {1}, pour pouvoir le demander à nouveau.',
        'Cancels the open season requests. Seasons already available are kept.': 'Annule les demandes de saisons en cours. Les saisons déjà disponibles sont conservées.',
        'Click again to confirm': 'Cliquez à nouveau pour confirmer',
        'Removing…': 'Retrait…',
        'Removed.': 'Retiré.',

        // Request dialog.
        'Request with {0}': 'Demander avec {0}',
        'Request in 4K': 'Demander en 4K',
        'Requesting…': 'Envoi de la demande…',
        'Request submitted.': 'Demande envoyée.',
        'Quality': 'Qualité',
        'Standard': 'Standard',
        'TV series': 'Série',
        'Movie': 'Film',
        'Close': 'Fermer',
        'Read more': 'Lire la suite',
        'Your account can\'t request from Jellyseerr. Ask your server admin.': 'Votre compte ne peut pas faire de demandes dans Jellyseerr. Contactez l\'administrateur du serveur.',
        'Loading seasons': 'Chargement des saisons',
        'Seasons': 'Saisons',
        'Season {0}': 'Saison {0}',
        '1 episode': '1 épisode',
        '{0} episodes': '{0} épisodes',
        'Clear': 'Tout désélectionner',
        'Select all': 'Tout sélectionner',
        'Select a season': 'Sélectionnez une saison',
        'Request 1 season': 'Demander 1 saison',
        'Request {0} seasons': 'Demander {0} saisons',
        'Request all {0} seasons': 'Demander les {0} saisons',
        'Request 1 season in 4K': 'Demander 1 saison en 4K',
        'Request {0} seasons in 4K': 'Demander {0} saisons en 4K',
        'Request all {0} seasons in 4K': 'Demander les {0} saisons en 4K',
        'Jellyseerr has no seasons for this show yet.': 'Jellyseerr n\'a pas encore de saisons pour cette série.',
        'Every season is already requested or available.': 'Toutes les saisons sont déjà demandées ou disponibles.',
        'Every season is already requested or available in 4K.': 'Toutes les saisons sont déjà demandées ou disponibles en 4K.',
        'Could not load seasons: {0}': 'Impossible de charger les saisons : {0}',
        'Not signed in': 'Non connecté'
    };

    function isFrench() {
        return /^fr\b/i.test(document.documentElement.lang || navigator.language || '');
    }

    // Translates a text, with {0}, {1}… replaced by the other arguments.
    function t(english) {
        var args = arguments;
        return ((isFrench() && FRENCH[english]) || english).replace(/\{(\d)\}/g, function (_, i) { return args[Number(i) + 1]; });
    }

    // "45.3", "45,3" in French.
    function formatNumber(value, decimals) {
        var text = value.toFixed(decimals);
        return isFrench() ? text.replace('.', ',') : text;
    }

    // Sent with every call to the server, images included, so that all of the page is in one language.
    function shareLanguage() {
        var language = (document.documentElement.lang || '').split('-')[0];
        if (/^[a-z]{2,3}$/i.test(language) && language !== state.language) {
            state.language = language;
            document.cookie = 'jsr-lang=' + language + '; path=/; SameSite=Lax';
        }
    }

    // ---------------------------------------------------------------- utils

    function escapeHtml(value) {
        return String(value == null ? '' : value)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    // Jellyfin serializes PascalCase by default; normalize to camelCase.
    function camelize(value) {
        if (Array.isArray(value)) {
            return value.map(camelize);
        }
        if (value && typeof value === 'object') {
            var out = {};
            Object.keys(value).forEach(function (k) {
                out[k.charAt(0).toLowerCase() + k.slice(1)] = camelize(value[k]);
            });
            return out;
        }
        return value;
    }

    function icon(name) {
        // Jellyfin web ships Material Icons with one class per glyph.
        return '<span class="material-icons ' + name + '" aria-hidden="true"></span>';
    }

    function downloadState(download) {
        return (download.stale && DOWNLOAD_STATES.stalled) || DOWNLOAD_STATES[download.state] || DOWNLOAD_STATES.downloading;
    }

    // "45.3%", or nothing where a percentage says nothing: queued hasn't started and importing is done.
    function downloadPercent(d) {
        return d.progress != null && (d.stale || (d.state !== 'queued' && d.state !== 'importing'))
            ? t('{0}%', formatNumber(Math.floor(d.progress * 1000) / 10, 1)) : '';
    }

    // Counts down between refreshes, from the completion time Radarr or Sonarr estimate.
    function timeLeft(d) {
        var end = d.state === 'downloading' && !d.stale && d.estimatedCompletion ? Date.parse(d.estimatedCompletion) : NaN;
        var s = Math.round((end - Date.now()) / 1000);
        if (isNaN(s) || s < 1) {
            return '';
        }
        var m = Math.floor(s / 60);
        var h = Math.floor(m / 60);
        return s < 60 ? t('{0} s', s)
            : m < 10 ? t('{0} min {1} s', m, s % 60)
            : m < 60 ? t('{0} min', m)
            : h < 48 ? (m % 60 ? t('{0} h {1} min', h, m % 60) : t('{0} h', h))
            : t('{0} days', Math.round(h / 24));
    }

    // What the state alone doesn't say: "45.3% · 4 min 20 s". Short for cards; on narrow ones
    // it wraps before the time, never inside it.
    function downloadDetail(d) {
        var detail = [downloadPercent(d), timeLeft(d)].filter(Boolean).map(function (x) { return x.replace(/ /g, '\u00a0'); }).join(' · ');
        return detail || (d.since && d.state === 'missing' ? t('for {0}', elapsed(d.since)) : '');
    }

    function formatSize(bytes) {
        var units = ['B', 'KB', 'MB', 'GB', 'TB'];
        var i = bytes > 0 ? Math.min(units.length - 1, Math.floor(Math.log(bytes) / Math.log(1024))) : 0;
        return formatNumber(bytes / Math.pow(1024, i), i > 2 ? 2 : 0) + ' ' + t(units[i]);
    }

    function setText(el, text) {
        if (el && el.textContent !== text) {
            el.textContent = text;
        }
    }

    function apiClient() {
        return window.ApiClient || null;
    }

    function currentUserId() {
        var client = apiClient();
        try {
            return client && client.getCurrentUserId ? client.getCurrentUserId() : null;
        } catch (e) {
            return null;
        }
    }

    function api(method, path, body) {
        var client = apiClient();
        if (!client || !client.accessToken || !client.accessToken()) {
            return Promise.reject(new Error(t('Not signed in')));
        }

        var options = {
            method: method,
            headers: {
                'Accept': 'application/json',
                'Accept-Language': document.documentElement.lang || navigator.language || 'en',
                'Authorization': 'MediaBrowser Token="' + client.accessToken() + '"'
            }
        };
        if (body !== undefined) {
            options.headers['Content-Type'] = 'application/json';
            options.body = JSON.stringify(body);
        }

        return fetch(client.getUrl('JellyseerrRequester/' + path), options).then(function (response) {
            return response.text().then(function (text) {
                var data = null;
                try {
                    data = text ? camelize(JSON.parse(text)) : null;
                } catch (e) {
                    data = null;
                }
                if (!response.ok) {
                    var err = new Error((data && data.message) || ('HTTP ' + response.status));
                    err.status = response.status;
                    throw err;
                }
                return data;
            });
        });
    }

    function getConfig() {
        var userId = currentUserId();
        if (state.config && state.configUserId === userId) {
            return Promise.resolve(state.config);
        }
        if (state.configPromise && state.configUserId === userId) {
            return state.configPromise;
        }

        if (state.configUserId !== userId) {
            // Someone else signed in: nothing of the previous user may show.
            ['discover', 'downloads', 'recommendations', 'seasonal'].forEach(function (list) {
                state[list] = null;
                state[list + 'Promise'] = null;
            });
        }
        state.configUserId = userId;
        state.configPromise = api('GET', 'Config').then(function (config) {
            state.config = config;
            state.configPromise = null;
            return config;
        }, function (err) {
            state.configPromise = null;
            throw err;
        });
        return state.configPromise;
    }

    // Jellyfin themes are mostly dark, but "Light" exists: match whichever is active.
    function isLightTheme() {
        var nodes = [document.querySelector('.backgroundContainer'), document.body, document.documentElement];
        for (var i = 0; i < nodes.length; i++) {
            if (!nodes[i]) {
                continue;
            }
            var m = /rgba?\(([^)]+)\)/.exec(getComputedStyle(nodes[i]).backgroundColor || '');
            var parts = m ? m[1].split(',').map(parseFloat) : null;
            if (parts && (parts.length < 4 || parts[3] > 0.5)) {
                return (0.299 * parts[0] + 0.587 * parts[1] + 0.114 * parts[2]) / 255 > 0.6;
            }
        }
        return false;
    }

    function uiClass() {
        return 'jsr-ui' + (isLightTheme() ? ' jsr-light' : '');
    }

    function toast(message, isError) {
        var el = document.createElement('div');
        el.className = uiClass() + ' jsr-toast' + (isError ? ' jsr-toast-error' : '');
        el.setAttribute('role', isError ? 'alert' : 'status');
        el.innerHTML = icon(isError ? 'error_outline' : 'check_circle') + '<span></span>';
        el.lastChild.textContent = message;
        document.body.appendChild(el);
        setTimeout(function () { el.classList.add('jsr-toast-show'); }, 10);
        setTimeout(function () {
            el.classList.remove('jsr-toast-show');
            setTimeout(function () { el.remove(); }, 300);
        }, 4000);
    }

    // ---------------------------------------------------------------- styles

    // Shape rule: containers (dialog, rows, notices, toast) are rounded, controls (buttons, pills) are full pills.
    function injectStyles() {
        if (document.getElementById('jsr-styles')) {
            return;
        }
        var css = [
            // Theme tokens. Indigo is Jellyseerr's brand color; status colors match the poster badges.
            '.jsr-ui{--jsr-surface:#1b1b21;--jsr-raised:rgba(255,255,255,.06);--jsr-raised-hover:rgba(255,255,255,.1);--jsr-border:rgba(255,255,255,.09);--jsr-text:#ececf1;--jsr-muted:rgba(236,236,241,.66);--jsr-accent:#4f46e5;--jsr-accent-hover:#6366f1;--jsr-accent-soft:rgba(99,102,241,.16);--jsr-accent-text:#a5b4fc;--jsr-danger:#fca5a5;--jsr-shadow:rgba(0,0,0,.5);',
            '--jsr-s2:#fbbf24;--jsr-s2b:rgba(217,119,6,.18);--jsr-s3:#93c5fd;--jsr-s3b:rgba(37,99,235,.2);--jsr-s4:#5eead4;--jsr-s4b:rgba(13,148,136,.2);--jsr-s5:#86efac;--jsr-s5b:rgba(22,163,74,.2);--jsr-s6:#fca5a5;--jsr-s6b:rgba(220,38,38,.2);}',
            '.jsr-ui.jsr-light{--jsr-surface:#fbfbfc;--jsr-raised:rgba(20,20,40,.05);--jsr-raised-hover:rgba(20,20,40,.09);--jsr-border:rgba(20,20,40,.1);--jsr-text:#18181f;--jsr-muted:rgba(24,24,31,.64);--jsr-accent-soft:rgba(79,70,229,.1);--jsr-accent-text:#4338ca;--jsr-danger:#b91c1c;--jsr-shadow:rgba(20,20,40,.22);',
            '--jsr-s2:#b45309;--jsr-s2b:rgba(217,119,6,.12);--jsr-s3:#1d4ed8;--jsr-s3b:rgba(37,99,235,.1);--jsr-s4:#0f766e;--jsr-s4b:rgba(13,148,136,.12);--jsr-s5:#15803d;--jsr-s5b:rgba(22,163,74,.12);--jsr-s6:#b91c1c;--jsr-s6b:rgba(220,38,38,.1);}',

            // Request button on detail pages: replaces Play, so it is the one filled button.
            '#' + BUTTON_ID + '{display:inline-flex;flex-direction:row;align-items:center;gap:.4em;min-height:2.5em;padding:.45em 1.3em .45em 1em;margin:0 .6em 0 0;border:0;border-radius:999px;background:#4f46e5;color:#fff;font:inherit;font-weight:600;cursor:pointer;transition:background .15s,transform .1s;}',
            '#' + BUTTON_ID + ':hover{background:#6366f1;}',
            '#' + BUTTON_ID + ':active{transform:scale(.97);}',
            '#' + BUTTON_ID + ':focus-visible{outline:2px solid #a5b4fc;outline-offset:2px;}',
            '#' + BUTTON_ID + ' .material-icons{font-size:1.35em;}',
            '#' + BUTTON_ID + '[aria-busy="true"]{opacity:.7;cursor:progress;}',
            '#' + BUTTON_ID + '.jsr-btn-stalled{background:#52525b;}',
            '#' + BUTTON_ID + '.jsr-btn-stalled:hover{background:#71717a;}',
            '#' + BUTTON_ID + '.jsr-btn-downloading{background:#2563eb;}',
            '#' + BUTTON_ID + '.jsr-btn-downloading:hover{background:#3b82f6;}',
            '#' + BUTTON_ID + '.jsr-floating{position:fixed;right:1.5em;bottom:1.5em;z-index:1000;box-shadow:0 8px 24px rgba(0,0,0,.4);}',

            // Virtual items can't be played: hide play overlays on their cards and play/shuffle/played on their pages.
            '.card[data-id^="4a535252"] .cardOverlayButton,.card[data-id^="4a535252"] .cardOverlayFab-primary,.card[data-id^="4a535252"] .cardOverlayButton-hover{display:none!important;}',
            'body.jsr-virtual-details .mainDetailButtons .btnPlay,body.jsr-virtual-details .mainDetailButtons .btnReplay,body.jsr-virtual-details .mainDetailButtons .btnResume,body.jsr-virtual-details .mainDetailButtons .btnShuffle,body.jsr-virtual-details .mainDetailButtons .btnInstantMix,body.jsr-virtual-details .mainDetailButtons .btnPlaystate,body.jsr-virtual-details .mainDetailButtons .btnDownload{display:none!important;}',

            // Home page rows. Card size and text come from Jellyfin's own card classes.
            '.jsr-discover-head{display:flex;align-items:center;gap:.5em;}',
            '.jsr-discover-head .sectionTitle{margin-right:auto;}',
            '.jsr-discover-link{flex:none;white-space:nowrap;display:inline-flex;align-items:center;gap:.25em;font-size:.9em;opacity:.75;color:inherit;text-decoration:none;}',
            '.jsr-discover-link:hover{opacity:1;text-decoration:underline;}',
            '.jsr-discover-link .material-icons{font-size:1.1em;}',
            '.jsr-discover-nav{display:inline-flex;align-items:center;justify-content:center;width:2.2em;height:2.2em;padding:0;border:0;border-radius:999px;background:none;color:inherit;cursor:pointer;opacity:.75;}',
            '.jsr-discover-nav:hover{opacity:1;background:rgba(128,128,128,.2);}',
            '@media (hover:none){.jsr-discover-nav{display:none;}}',
            '.jsr-discover-track{display:flex;overflow-x:auto;overflow-y:hidden;scroll-snap-type:x proximity;scroll-padding:0 3.3%;scrollbar-width:none;padding-top:.6em;padding-bottom:.4em;}',
            '.jsr-discover-track::-webkit-scrollbar{display:none;}',
            '.jsr-discover-track>.card{flex:none;scroll-snap-align:start;color:inherit;text-decoration:none;}',
            '.jsr-discover-track .cardImageContainer{overflow:hidden;}',
            '.jsr-card-img{position:absolute;inset:0;width:100%;height:100%;object-fit:cover;}',
            '.jsr-card-flag{position:absolute;top:.4em;right:.4em;display:flex;align-items:center;justify-content:center;width:1.8em;height:1.8em;border-radius:999px;background:#16a34a;color:#fff;box-shadow:0 2px 6px rgba(0,0,0,.4);}',
            '.jsr-card-flag .material-icons{font-size:1.2em;}',
            '.jsr-discover-track>.card:focus-visible{outline:none;}',
            'button.card.jsr-dl-card{border:0;padding:0;background:none;font:inherit;text-align:inherit;cursor:pointer;}',
            // Download status on a card: icon on a colored disc, state, details and progress, like the poster badges.
            '.jsr-card-status{--jsr-tone:#2563eb;position:absolute;left:0;right:0;bottom:0;display:grid;grid-template-columns:auto minmax(0,1fr);align-items:center;gap:.15em .5em;padding:2.6em .6em .6em;color:#fff;text-align:left;line-height:1.25;background:linear-gradient(to bottom,transparent,rgba(0,0,0,.76) 45%,rgba(0,0,0,.92));}',
            '.jsr-card-status.jsr-tone-importing{--jsr-tone:#0f766e;}',
            '.jsr-card-status.jsr-tone-idle{--jsr-tone:#52525b;}',
            '.jsr-card-disc{display:flex;align-items:center;justify-content:center;width:1.9em;height:1.9em;border-radius:999px;background:var(--jsr-tone);}',
            '.jsr-card-disc .material-icons{font-size:1.2em;}',
            '.jsr-card-state{min-width:0;}',
            '.jsr-card-state b,.jsr-card-state span{display:block;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;}',
            '.jsr-card-state b{font-size:.95em;font-weight:700;white-space:normal;}',
            '.jsr-card-state span{font-size:.8em;color:rgba(255,255,255,.85);white-space:normal;}',
            '@media (max-width:600px){.jsr-card-status{column-gap:.35em;padding-left:.45em;padding-right:.45em;}.jsr-card-disc{width:1.5em;height:1.5em;}.jsr-card-state b{font-size:.85em;}}',
            '.jsr-card-bar{grid-column:1/-1;height:.3em;margin-top:.35em;border-radius:999px;background:rgba(255,255,255,.27);overflow:hidden;}',
            '.jsr-card-bar>span{display:block;height:100%;border-radius:999px;background:var(--jsr-tone);}',
            '.jsr-card-bar>span,.jsr-dl-bar>span{transition:width .8s ease-out;}',
            '.jsr-tone-active .jsr-card-bar>span{background:#3b82f6;}',
            '.jsr-tone-idle .jsr-card-bar>span{background:#d4d4d8;}',
            // Two lines, so the title in "Because you watched…" isn't cut off.
            '.jsr-recommendations .cardText-secondary{white-space:normal;display:-webkit-box;-webkit-box-orient:vertical;-webkit-line-clamp:2;overflow:hidden;line-height:1.3;height:auto;}',
            '.jsr-discover-track>.card:focus-visible .cardScalable{outline:3px solid #a5b4fc;outline-offset:2px;border-radius:.2em;}',

            // Dialog.
            '.jsr-overlay{position:fixed;inset:0;z-index:100000;background:rgba(8,8,12,.72);display:flex;align-items:center;justify-content:center;padding:16px;}',
            '.jsr-dialog{position:relative;display:flex;flex-direction:column;width:100%;max-width:38em;max-height:90vh;max-height:90dvh;overflow:hidden;background:var(--jsr-surface);color:var(--jsr-text);border-radius:16px;box-shadow:0 24px 64px var(--jsr-shadow);}',
            '.jsr-hero{position:absolute;top:0;left:0;right:0;height:11em;background:center 25%/cover no-repeat;opacity:.55;}',
            '.jsr-hero::after{content:"";position:absolute;inset:0;background:linear-gradient(to bottom,transparent 15%,var(--jsr-surface));}',
            '.jsr-light .jsr-hero{opacity:.35;}',
            '.jsr-close{position:absolute;top:.7em;right:.7em;z-index:2;display:flex;align-items:center;justify-content:center;width:2.4em;height:2.4em;padding:0;border:0;border-radius:999px;background:rgba(0,0,0,.4);color:#fff;cursor:pointer;}',
            '.jsr-close:hover{background:rgba(0,0,0,.6);}',
            '.jsr-head{position:relative;display:flex;align-items:flex-end;gap:1.1em;padding:1.6em 1.5em 0;}',
            '.jsr-has-hero .jsr-head{padding-top:5em;}',
            '.jsr-poster{flex:none;width:6.5em;aspect-ratio:2/3;object-fit:cover;border-radius:10px;box-shadow:0 8px 24px var(--jsr-shadow);background:var(--jsr-raised);}',
            '.jsr-head-text{min-width:0;flex:1;padding-right:2.5em;}',
            '.jsr-dialog h2{margin:0;font-size:1.45em;line-height:1.2;font-weight:700;}',
            '.jsr-meta{display:flex;flex-wrap:wrap;align-items:center;gap:.25em 1em;margin-top:.35em;color:var(--jsr-muted);font-size:.9em;}',
            '.jsr-meta .material-icons{font-size:1.15em;vertical-align:-.2em;margin-right:.15em;color:#fbbf24;}',
            '.jsr-status-slot:not(:empty){margin-top:.6em;}',
            '.jsr-scroll{flex:1 1 auto;min-height:0;overflow:auto;padding:1.2em 1.5em .4em;}',
            '.jsr-overview{margin:0;line-height:1.55;color:var(--jsr-muted);display:-webkit-box;-webkit-box-orient:vertical;-webkit-line-clamp:4;overflow:hidden;}',
            '.jsr-overview.jsr-open{display:block;}',
            '.jsr-text-btn{border:0;background:none;padding:.2em 0;font:inherit;font-size:.9em;font-weight:600;color:var(--jsr-accent-text);cursor:pointer;}',
            '.jsr-text-btn:hover{text-decoration:underline;}',
            '.jsr-body>*{margin-top:1.2em;}',
            '.jsr-field-label{font-weight:600;margin-bottom:.5em;}',
            '.jsr-list-head{display:flex;align-items:center;justify-content:space-between;margin-bottom:.4em;}',
            '.jsr-list{display:grid;gap:.25em;}',
            '.jsr-row{display:grid;grid-template-columns:1.4em minmax(0,1fr) auto auto;align-items:center;gap:.75em;padding:.6em .8em;border-radius:10px;cursor:pointer;transition:background .15s;}',
            '.jsr-row:hover{background:var(--jsr-raised);}',
            '.jsr-row.jsr-row-on{background:var(--jsr-accent-soft);}',
            '.jsr-row input{width:1.15em;height:1.15em;margin:0;accent-color:#6366f1;cursor:pointer;}',
            '.jsr-row-locked{cursor:default;}',
            '.jsr-row-locked:hover{background:none;}',
            '.jsr-row-locked .material-icons{font-size:1.2em;color:var(--jsr-muted);}',
            '.jsr-row-locked .jsr-row-name{color:var(--jsr-muted);}',
            '.jsr-row-name{overflow:hidden;text-overflow:ellipsis;white-space:nowrap;}',
            '.jsr-row-sub{color:var(--jsr-muted);font-size:.85em;white-space:nowrap;}',
            '.jsr-pill{display:inline-block;padding:.2em .7em;border-radius:999px;font-size:.78em;font-weight:600;white-space:nowrap;color:var(--jsr-c);background:var(--jsr-b);}',
            '.jsr-pill-2{--jsr-c:var(--jsr-s2);--jsr-b:var(--jsr-s2b);}',
            '.jsr-pill-3{--jsr-c:var(--jsr-s3);--jsr-b:var(--jsr-s3b);}',
            '.jsr-pill-4{--jsr-c:var(--jsr-s4);--jsr-b:var(--jsr-s4b);}',
            '.jsr-pill-5{--jsr-c:var(--jsr-s5);--jsr-b:var(--jsr-s5b);}',
            '.jsr-pill-active{--jsr-c:var(--jsr-s3);--jsr-b:var(--jsr-s3b);}',
            '.jsr-pill-importing{--jsr-c:var(--jsr-s4);--jsr-b:var(--jsr-s4b);}',
            '.jsr-pill-idle{--jsr-c:var(--jsr-muted);--jsr-b:var(--jsr-raised-hover);}',
            '.jsr-pill-6{--jsr-c:var(--jsr-s6);--jsr-b:var(--jsr-s6b);}',
            // Download panel in the dialog.
            '.jsr-dl{padding:.85em 1em;border-radius:10px;background:var(--jsr-s3b);}',
            '.jsr-dl.jsr-stale{background:var(--jsr-raised);}',
            '.jsr-dl-head{display:flex;align-items:center;gap:.5em;font-weight:600;}',
            '.jsr-dl-head .material-icons{font-size:1.3em;color:var(--jsr-s3);}',
            '.jsr-dl.jsr-stale .jsr-dl-head .material-icons{color:var(--jsr-muted);}',
            '.jsr-dl-age{margin-left:auto;font-weight:400;font-size:.85em;color:var(--jsr-muted);}',
            '.jsr-dl-bar{height:.4em;margin-top:.7em;border-radius:999px;background:var(--jsr-raised-hover);overflow:hidden;}',
            '.jsr-dl-bar>span{display:block;height:100%;border-radius:999px;background:var(--jsr-s3);}',
            '.jsr-dl.jsr-stale .jsr-dl-bar>span{background:var(--jsr-muted);}',
            '.jsr-dl-text{margin-top:.55em;line-height:1.45;font-size:.92em;color:var(--jsr-muted);}',
            '.jsr-dl-actions{display:flex;flex-wrap:wrap;align-items:center;gap:.5em 1em;margin-top:.8em;}',
            '.jsr-dl-actions .jsr-row-sub{white-space:normal;}',
            '.jsr-btn-danger{background:#dc2626;color:#fff;}',
            '.jsr-btn-danger:hover{background:#ef4444;}',
            '.jsr-btn-danger[disabled]:hover{background:#dc2626;}',
            '.jsr-segment{display:inline-flex;padding:3px;border-radius:999px;background:var(--jsr-raised);}',
            '.jsr-segment button{border:0;border-radius:999px;padding:.4em 1.1em;background:none;color:var(--jsr-muted);font:inherit;font-weight:600;cursor:pointer;}',
            '.jsr-segment button[aria-checked="true"]{background:var(--jsr-surface);color:var(--jsr-text);box-shadow:0 1px 3px var(--jsr-shadow);}',
            '.jsr-notice,.jsr-error{display:flex;align-items:flex-start;gap:.6em;padding:.75em .9em;border-radius:10px;background:var(--jsr-raised);line-height:1.45;font-size:.92em;}',
            '.jsr-notice .material-icons,.jsr-error .material-icons{font-size:1.3em;flex:none;}',
            '.jsr-notice .material-icons{color:var(--jsr-accent-text);}',
            '.jsr-error{margin-top:1em;color:var(--jsr-danger);background:var(--jsr-s6b);}',
            '.jsr-error[hidden]{display:none;}',
            '.jsr-skel{height:2.6em;border-radius:10px;background:var(--jsr-raised);}',
            '.jsr-footer{display:flex;flex-wrap:wrap;align-items:center;justify-content:flex-end;gap:.75em 1em;padding:1em 1.5em;border-top:1px solid var(--jsr-border);}',
            '.jsr-link{display:inline-flex;align-items:center;gap:.3em;margin-right:auto;color:var(--jsr-accent-text);font-size:.9em;font-weight:600;text-decoration:none;}',
            '.jsr-link:hover{text-decoration:underline;}',
            '.jsr-link .material-icons{font-size:1.1em;}',
            '.jsr-btn{border:0;border-radius:999px;padding:.65em 1.4em;font:inherit;font-weight:600;white-space:nowrap;cursor:pointer;background:var(--jsr-raised);color:var(--jsr-text);transition:background .15s,transform .1s;}',
            '.jsr-btn:hover{background:var(--jsr-raised-hover);}',
            '.jsr-btn:active{transform:scale(.97);}',
            '.jsr-btn-primary{background:var(--jsr-accent);color:#fff;}',
            '.jsr-btn-primary:hover{background:var(--jsr-accent-hover);}',
            '.jsr-btn[disabled]{opacity:.5;cursor:default;transform:none;}',
            '.jsr-btn-primary[disabled]:hover{background:var(--jsr-accent);}',
            '.jsr-ui button:focus-visible,.jsr-ui a:focus-visible,.jsr-ui input:focus-visible{outline:2px solid var(--jsr-accent-text);outline-offset:2px;}',

            // Toast.
            '.jsr-toast{position:fixed;left:50%;bottom:2em;z-index:100001;display:flex;align-items:center;gap:.6em;max-width:min(32em,90vw);padding:.8em 1.2em .8em 1em;border-radius:12px;background:var(--jsr-surface);color:var(--jsr-text);box-shadow:0 8px 32px var(--jsr-shadow);opacity:0;transform:translate(-50%,1em);transition:opacity .25s,transform .25s;}',
            '.jsr-toast .material-icons{color:var(--jsr-s5);flex:none;}',
            '.jsr-toast-error .material-icons{color:var(--jsr-danger);}',
            '.jsr-toast-show{opacity:1;transform:translate(-50%,0);}',

            // Motion only acknowledges opening and loading; none of it when the user asks for less.
            '@media (prefers-reduced-motion:no-preference){',
            '.jsr-overlay{animation:jsr-fade .18s ease-out;}',
            '.jsr-dialog{animation:jsr-pop .26s cubic-bezier(.16,1,.3,1);}',
            '.jsr-skel{animation:jsr-pulse 1.2s ease-in-out infinite alternate;}',
            '}',
            '@media (prefers-reduced-motion:reduce){.jsr-toast,.jsr-btn,.jsr-row,.jsr-card-bar>span,.jsr-dl-bar>span,#' + BUTTON_ID + '{transition:none;}}',
            '@keyframes jsr-fade{from{opacity:0;}}',
            '@keyframes jsr-pop{from{opacity:0;transform:translateY(12px) scale(.98);}}',
            '@keyframes jsr-pulse{to{opacity:.45;}}',

            '@media (max-width:600px){.jsr-overlay{padding:0;align-items:flex-end;}.jsr-dialog{max-width:none;border-radius:16px 16px 0 0;}.jsr-poster{width:5em;}.jsr-head,.jsr-scroll,.jsr-footer{padding-left:1em;padding-right:1em;}.jsr-has-hero .jsr-head{padding-top:4em;}}'
        ].join('\n');
        var style = document.createElement('style');
        style.id = 'jsr-styles';
        style.textContent = css;
        document.head.appendChild(style);
    }

    // ---------------------------------------------------------------- detail page

    function parseVirtualId(id) {
        var m = VIRTUAL_ID.exec(String(id || '').replace(/-/g, ''));
        if (!m) {
            return null;
        }
        var kind = parseInt(m[1], 16);
        return {
            mediaType: kind === 1 ? 'movie' : 'tv',
            season: kind === 3 ? parseInt(m[2], 16) : null,
            tmdbId: parseInt(m[3], 16)
        };
    }

    function currentDetailsId() {
        var hash = window.location.hash || '';
        if (!/^#!?\/details/i.test(hash)) {
            return null;
        }
        var qIndex = hash.indexOf('?');
        return new URLSearchParams(qIndex >= 0 ? hash.slice(qIndex + 1) : '').get('id');
    }

    function visibleDetailPage() {
        var pages = document.querySelectorAll('#itemDetailPage:not(.hide), .itemDetailPage:not(.hide)');
        for (var i = pages.length - 1; i >= 0; i--) {
            if (pages[i].getClientRects().length) {
                return pages[i];
            }
        }
        return null;
    }

    function removeButton() {
        var btn = document.getElementById(BUTTON_ID);
        if (btn) {
            btn.remove();
        }
    }

    // Resolves to { requestable, download } for this title (cached per page view): whether something can still
    // be requested, and the download in progress, if any.
    function titleState(virtualId) {
        var key = JSON.stringify(virtualId);
        if (!state.requestable[key]) {
            var title = api('GET', 'Title/' + virtualId.mediaType + '/' + virtualId.tmdbId);
            var requestable = virtualId.mediaType === 'movie'
                ? title.then(function (item) {
                    return canRequestStatus(item.status) || !!(state.config && state.config.enable4K && canRequestStatus(item.status4K));
                })
                : api('GET', 'Tv/' + virtualId.tmdbId).then(function (tv) {
                    return (tv.seasons || []).some(function (s) {
                        return (virtualId.season == null || s.seasonNumber === virtualId.season) && canRequestStatus(s.status);
                    });
                });
            state.requestable[key] = Promise.all([requestable, title]).then(function (res) {
                return { requestable: res[0], download: res[1].download || null };
            }).catch(function () { return { requestable: false, download: null }; });
        }
        return state.requestable[key];
    }

    function ensureButton(virtualId) {
        titleState(virtualId).then(function (st) {
            var id = currentDetailsId();
            var current = id && parseVirtualId(id);
            var mode = st.requestable ? 'request' : st.download ? (st.download.stale ? 'stalled' : 'downloading') : null;
            if (mode && current && JSON.stringify(current) === JSON.stringify(virtualId)) {
                state.pageDownload = st.download ? JSON.stringify(virtualId) : null;
                placeButton(virtualId, mode, st.download);
            } else if (!mode) {
                removeButton();
            }
        });
    }

    function placeButton(virtualId, mode, download) {
        var page = visibleDetailPage();
        var container = page && page.querySelector('.mainDetailButtons, .detailButtons');
        var btn = document.getElementById(BUTTON_ID);
        var key = JSON.stringify(virtualId) + mode + (download ? downloadState(download).label : '');
        if (btn && btn.getAttribute('data-key') === key
            && ((container && container.contains(btn)) || (!container && btn.classList.contains('jsr-floating')))) {
            if (mode === 'downloading') {
                setText(btn.lastChild, downloadDetail(download) || t(downloadState(download).label));
                btn.title = download.summary || '';
            }
            return;
        }
        if (btn) {
            btn.remove();
        }

        btn = document.createElement('button');
        btn.id = BUTTON_ID;
        btn.type = 'button';
        btn.setAttribute('data-key', key);
        var serverName = (state.config && state.config.serverName) || 'Jellyseerr';
        if (mode === 'request') {
            btn.innerHTML = icon('add') + '<span>' + t('Request') + '</span>';
            btn.title = t('Request with {0}', serverName);
        } else {
            btn.innerHTML = icon(downloadState(download).icon) + '<span></span>';
            btn.lastChild.textContent = (mode === 'downloading' && downloadDetail(download)) || t(downloadState(download).label);
            btn.title = download.summary || '';
        }
        var variant = mode === 'request' ? '' : mode === 'stalled' ? ' jsr-btn-stalled' : ' jsr-btn-downloading';
        if (container) {
            btn.className = 'button-flat detailButton' + variant;
            container.insertBefore(btn, container.firstChild);
        } else {
            btn.className = 'jsr-floating' + variant;
            document.body.appendChild(btn);
        }
        btn.addEventListener('click', function () {
            if (btn.getAttribute('aria-busy') === 'true') {
                return;
            }
            btn.setAttribute('aria-busy', 'true');
            Promise.all([api('GET', 'Title/' + virtualId.mediaType + '/' + virtualId.tmdbId), getConfig()]).then(function (res) {
                openDialog(res[0], virtualId.season);
            }).catch(function (err) {
                toast(err.message, true);
            }).then(function () {
                btn.removeAttribute('aria-busy');
            });
        });
    }

    function tick() {
        shareLanguage();
        liveTick();
        if (apiClient() && isHomeRoute()) {
            getConfig().then(function (config) {
                if (config.configured && config.downloadsRow) {
                    ensureDownloadsRow(config);
                }
                if (config.configured && config.seasonalRows) {
                    ensureSeasonalRows(config);
                }
                if (config.configured && config.recommendationsRow) {
                    ensureRecommendationsRow(config);
                }
                if (config.configured && config.discoverRows) {
                    ensureDiscoverRows(config);
                }
            }, function () {});
        }

        var id = currentDetailsId();
        var virtualId = id && parseVirtualId(id);
        document.body.classList.toggle('jsr-virtual-details', !!virtualId);
        if (!virtualId || !apiClient()) {
            removeButton();
            state.requestable = {};
            return;
        }
        getConfig().then(function (config) {
            if (config.requestButton) {
                ensureButton(virtualId);
            }
        }, function () {});
    }

    // ---------------------------------------------------------------- home page rows

    function isHomeRoute() {
        var hash = window.location.hash || '';
        return /^#!?\/home(\.html)?(\?|$)/i.test(hash) || hash === '' || hash === '#' || hash === '#/';
    }

    // The home tab's sections container (Jellyfin rebuilds it now and then, so this is checked on every tick).
    function homeSectionsContainer() {
        var nodes = document.querySelectorAll('#indexPage:not(.hide) .homeSectionsContainer, .homePage:not(.hide) .homeSectionsContainer, #homeTab .sections');
        for (var i = nodes.length - 1; i >= 0; i--) {
            if (nodes[i].getClientRects().length) {
                return nodes[i];
            }
        }
        return null;
    }

    // Loads a home page list once for all callers, and keeps it for ttl. fetchList resolves to the list.
    function loadList(name, ttl, fetchList) {
        if (state[name] && Date.now() - state[name + 'At'] < ttl) {
            return Promise.resolve(state[name]);
        }
        if (!state[name + 'Promise']) {
            var userId = currentUserId();
            var failed = false;
            var promise = fetchList(function (err) {
                console.warn('Jellyseerr Requester: could not load ' + name, err);
                failed = true;
                return [];
            }).then(function (list) {
                if (state[name + 'Promise'] !== promise || currentUserId() !== userId) {
                    return [];
                }
                state[name] = list;
                state[name + 'At'] = Date.now() - (failed ? ttl - RETRY_AFTER : 0);
                state[name + 'Promise'] = null;
                return list;
            });
            state[name + 'Promise'] = promise;
        }
        return state[name + 'Promise'];
    }

    function resultsOf(res) {
        return (res && res.results) || [];
    }

    function loadDiscover() {
        return loadList('discover', DISCOVER_TTL, function (onError) {
            return Promise.all(DISCOVER_ROWS.map(function (row) {
                return api('GET', 'Discover/' + row.list).then(resultsOf).catch(onError);
            }));
        });
    }

    function ensureDiscoverRows(config) {
        var container = homeSectionsContainer();
        if (!container || container.querySelector('.jsr-discover')) {
            return;
        }
        loadDiscover().then(function (lists) {
            // Re-check: the page may have changed or another tick may have added the rows meanwhile.
            var target = homeSectionsContainer();
            if (!target || target.querySelector('.jsr-discover') || !isHomeRoute()) {
                return;
            }
            var wrap = document.createElement('div');
            wrap.className = 'jsr-discover';
            DISCOVER_ROWS.forEach(function (row, i) {
                if (lists[i] && lists[i].length) {
                    wrap.appendChild(discoverSection({ list: row.list, title: t(row.title) }, lists[i], config));
                }
            });
            if (wrap.childNodes.length) {
                target.appendChild(wrap);
            }
        });
    }

    function loadDownloads() {
        return loadList('downloads', DOWNLOADS_TTL, function (onError) {
            return api('GET', 'Downloads').then(resultsOf).catch(onError);
        });
    }

    function loadRecommendations() {
        return loadList('recommendations', RECOMMENDATIONS_TTL, function (onError) {
            return api('GET', 'Recommendations').then(resultsOf).catch(onError);
        });
    }

    // Based on what the user watched and liked. Sits between the seasonal (or Downloads) and Trending rows.
    function ensureRecommendationsRow(config) {
        var container = homeSectionsContainer();
        if (!container || container.querySelector('.jsr-recommendations') || container.getAttribute('data-jsr-rec-loading')) {
            return;
        }
        container.setAttribute('data-jsr-rec-loading', '1');
        loadRecommendations().then(function (items) {
            container.removeAttribute('data-jsr-rec-loading');
            var target = homeSectionsContainer();
            if (!target || target.querySelector('.jsr-recommendations') || !isHomeRoute() || !items.length) {
                return;
            }
            var wrap = document.createElement('div');
            wrap.className = 'jsr-recommendations';
            wrap.appendChild(discoverSection({ list: 'recommendations', title: t('Recommended for you'), noLink: true }, items, config));
            target.insertBefore(wrap, target.querySelector('.jsr-discover'));
        });
    }

    function loadSeasonal() {
        return loadList('seasonal', DISCOVER_TTL, function (onError) {
            return api('GET', 'Seasonal').catch(onError).then(function (rows) { return rows || []; });
        });
    }

    // Rows for the time of year (Christmas movies in December…), when there are any. They sit above Recommended
    // for you; their titles come from the server, already translated.
    function ensureSeasonalRows(config) {
        var container = homeSectionsContainer();
        if (!container || container.querySelector('.jsr-seasonal') || container.getAttribute('data-jsr-season-loading')) {
            return;
        }
        container.setAttribute('data-jsr-season-loading', '1');
        loadSeasonal().then(function (rows) {
            container.removeAttribute('data-jsr-season-loading');
            var target = homeSectionsContainer();
            if (!target || target.querySelector('.jsr-seasonal') || !isHomeRoute()) {
                return;
            }
            var wrap = document.createElement('div');
            wrap.className = 'jsr-seasonal';
            rows.forEach(function (row) {
                if (row.results && row.results.length) {
                    wrap.appendChild(discoverSection({ list: row.list, title: row.title, noLink: true }, row.results, config));
                }
            });
            if (wrap.childNodes.length) {
                target.insertBefore(wrap, target.querySelector('.jsr-recommendations, .jsr-discover'));
            }
        });
    }

    // ---------------------------------------------------------------- live download progress

    // Runs fn when its interval has passed, one at a time; waits longer after each failure, up to a minute.
    function refreshLive(live, fn) {
        var seconds = (state.config && state.config.downloadsRefreshSeconds) || 5;
        var wait = Math.min(60, seconds * Math.pow(2, live.failures)) * 1000;
        if (live.busy || Date.now() - live.at < wait) {
            return;
        }
        live.busy = true;
        live.at = Date.now();
        fn().then(function () { live.failures = 0; }, function () { live.failures++; }).then(function () { live.busy = false; });
    }

    // Called on every tick: refreshes the downloads on screen, and counts their time left down in between.
    function liveTick() {
        if (document.hidden || !apiClient()) {
            return;
        }

        var row = isHomeRoute() && homeSectionsContainer() && homeSectionsContainer().querySelector('.jsr-downloads');
        if (row) {
            updateDownloadCards(row);
            refreshLive(state.live.row, function () {
                return api('GET', 'Downloads?live=true').then(function (res) {
                    state.downloads = (res && res.results) || [];
                    state.downloadsAt = Date.now();
                    if (document.contains(row)) {
                        applyDownloads(row);
                    }
                });
            });
        }

        // The title in the open dialog, otherwise the one whose page this is.
        var pageId = parseVirtualId(currentDetailsId());
        var target = state.dialog || pageId;
        var shown = state.dialog ? true : pageId && state.pageDownload === JSON.stringify(pageId);
        if (!target || !shown) {
            return;
        }
        if (state.dialog) {
            state.dialog.update();
        }
        refreshLive(state.live.title, function () {
            return api('GET', 'Title/' + target.mediaType + '/' + target.tmdbId + '?live=true').then(function (title) {
                if (state.dialog && state.dialog === target) {
                    state.dialog.update(title);
                }
                if (pageId && pageId.tmdbId === title.id && pageId.mediaType === title.mediaType) {
                    var key = JSON.stringify(pageId);
                    if (!title.download) {
                        // Finished or removed: look again at what can be requested.
                        delete state.requestable[key];
                        state.pageDownload = null;
                    } else if (state.requestable[key]) {
                        state.requestable[key] = state.requestable[key].then(function (st) {
                            return { requestable: st.requestable, download: title.download };
                        });
                    }
                }
            });
        });
    }

    function downloadKey(item) {
        return item.mediaType + ':' + item.tmdbId + ':' + item.title;
    }

    // Updates the cards in place; the row is only drawn again when a title joins, leaves or moves.
    function applyDownloads(row) {
        var cards = row.querySelectorAll('.jsr-dl-card');
        var same = cards.length === state.downloads.length && state.downloads.every(function (item, i) {
            return cards[i].getAttribute('data-key') === downloadKey(item);
        });
        if (same) {
            updateDownloadCards(row);
        } else {
            var parent = row.parentNode;
            var next = row.nextSibling;
            var scroll = row.querySelector('.jsr-discover-track').scrollLeft;
            var focused = row.contains(document.activeElement) && document.activeElement.getAttribute('data-key');
            row.remove();
            if (state.downloads.length) {
                var fresh = downloadsRow(state.downloads, state.config || {});
                parent.insertBefore(fresh, next);
                fresh.querySelector('.jsr-discover-track').scrollLeft = scroll;
                fresh.querySelectorAll('.jsr-dl-card').forEach(function (card) {
                    if (focused && card.getAttribute('data-key') === focused) {
                        card.focus();
                    }
                });
            }
        }

        // The same titles in the other rows: their badge is part of the poster.
        state.downloads.forEach(function (item) {
            if (!item.imageTag) {
                return;
            }
            document.querySelectorAll('.jsr-card-img[data-item="' + item.itemId + '"]').forEach(function (img) {
                var src = posterUrl(item.itemId, item.imageTag);
                if (img.getAttribute('data-src') === src) {
                    return;
                }
                img.setAttribute('data-src', src);
                // Loaded aside first, so the card doesn't blink.
                var next = new Image();
                next.onload = function () { img.src = src; };
                next.src = src;
            });
        });
    }

    function updateDownloadCards(row) {
        var cards = row.querySelectorAll('.jsr-dl-card');
        (state.downloads || []).forEach(function (item, i) {
            var card = cards[i];
            if (!card || !item.download || card.getAttribute('data-key') !== downloadKey(item)) {
                return;
            }
            var d = item.download;
            var status = card.querySelector('.jsr-card-status');
            var detail = downloadDetail(d);
            if (status.getAttribute('data-shape') !== statusShape(d)) {
                status.outerHTML = downloadStatus(d);
                return;
            }
            if (detail) {
                setText(status.querySelector('.jsr-card-state span'), detail);
            }
            if (downloadPercent(d)) {
                status.querySelector('.jsr-card-bar>span').style.width = (d.progress * 100).toFixed(1) + '%';
            }
            var label = downloadCardLabel(item);
            if (card.title !== label) {
                card.title = label;
                card.setAttribute('aria-label', label);
            }
        });
    }

    // Requests being downloaded, stuck ones first. Sits above the Trending rows; kept live by liveTick.
    function ensureDownloadsRow(config) {
        var container = homeSectionsContainer();
        if (!container || container.querySelector('.jsr-downloads') || container.getAttribute('data-jsr-dl-loading')) {
            return;
        }
        container.setAttribute('data-jsr-dl-loading', '1');
        loadDownloads().then(function (items) {
            container.removeAttribute('data-jsr-dl-loading');
            var target = homeSectionsContainer();
            if (!target || target.querySelector('.jsr-downloads') || !isHomeRoute() || !items.length) {
                return;
            }
            target.insertBefore(downloadsRow(items, config), target.querySelector('.jsr-seasonal, .jsr-recommendations, .jsr-discover'));
        });
    }

    function downloadsRow(items, config) {
        var wrap = document.createElement('div');
        wrap.className = 'jsr-downloads';
        var stalled = items.filter(function (i) { return i.download && i.download.stale; }).length;
        wrap.appendChild(discoverSection({
            list: 'downloads',
            title: stalled ? t('Downloads · {0} not available yet', stalled) : t('Downloads'),
            link: config.publicUrl ? config.publicUrl + '/requests?filter=processing' : null
        }, items, config));
        wrap.querySelectorAll('.jsr-dl-card').forEach(function (card) {
            card.addEventListener('click', function () {
                if (card.getAttribute('aria-busy') === 'true') {
                    return;
                }
                card.setAttribute('aria-busy', 'true');
                api('GET', 'Title/' + card.getAttribute('data-type') + '/' + card.getAttribute('data-tmdb')).then(function (item) {
                    openDialog(item, null);
                }, function (err) {
                    toast(err.message, true);
                }).then(function () {
                    card.removeAttribute('aria-busy');
                });
            });
        });
        return wrap;
    }

    function downloadCardLabel(item) {
        return item.title + (item.year ? ' (' + item.year + ')' : '') + ': ' + ((item.download && item.download.summary) || '') +
            (item.requestedBy ? ' ' + t('Requested by {0}.', item.requestedBy) : '');
    }

    // What the status overlay is made of; while it's the same, only its text and bar need updating.
    function statusShape(d) {
        return [downloadState(d).label, downloadDetail(d) ? 'detail' : '', downloadPercent(d) ? 'bar' : ''].join(',');
    }

    function downloadStatus(d) {
        var st = downloadState(d);
        var detail = downloadDetail(d);
        return '<div class="jsr-card-status jsr-tone-' + st.tone + '" data-shape="' + statusShape(d) + '">' +
            '<span class="jsr-card-disc">' + icon(st.icon) + '</span>' +
            '<span class="jsr-card-state"><b>' + escapeHtml(t(st.label)) + '</b>' + (detail ? '<span>' + escapeHtml(detail) + '</span>' : '') + '</span>' +
            (downloadPercent(d) ? '<span class="jsr-card-bar"><span style="width:' + (d.progress * 100).toFixed(1) + '%"></span></span>' : '') +
            '</div>';
    }

    function downloadCard(item) {
        var label = downloadCardLabel(item);
        return '<button type="button" class="card overflowPortraitCard card-hoverable jsr-dl-card" data-type="' + escapeHtml(item.mediaType) +
            '" data-tmdb="' + escapeHtml(item.tmdbId) + '" data-key="' + escapeHtml(downloadKey(item)) + '" title="' + escapeHtml(label) + '" aria-label="' + escapeHtml(label) + '">' +
            '<div class="cardBox cardBox-bottompadded">' +
            '<div class="cardScalable">' +
            '<div class="cardPadder cardPadder-overflowPortrait"></div>' +
            '<div class="cardImageContainer coveredImage cardContent">' +
            (item.posterPath ? '<img class="jsr-card-img" loading="lazy" decoding="async" alt="" src="' + POSTER_BASE + escapeHtml(item.posterPath) + '">' : '') +
            downloadStatus(item.download || {}) +
            '</div></div>' +
            '<div class="cardText cardTextCentered cardText-first"><bdi>' + escapeHtml(item.title) + '</bdi></div>' +
            '<div class="cardText cardTextCentered cardText-secondary"><bdi>' + escapeHtml(item.requestedBy || item.year || '') + '</bdi></div>' +
            '</div></button>';
    }

    function discoverSection(row, items, config) {
        var client = apiClient();
        var serverId = client.serverId ? client.serverId() : '';
        var serverName = config.serverName || 'Jellyseerr';
        var section = document.createElement('div');
        section.className = 'verticalSection jsr-discover-section';
        section.innerHTML =
            '<div class="sectionTitleContainer sectionTitleContainer-cards padded-left padded-right jsr-discover-head">' +
            '<h2 class="sectionTitle sectionTitle-cards">' + escapeHtml(row.title) + '</h2>' +
            (!row.noLink && (row.link || config.publicUrl)
                ? '<a class="jsr-discover-link" target="_blank" rel="noopener" href="' + escapeHtml(row.link || (config.publicUrl + '/discover/' + row.list)) + '">' +
                  escapeHtml(t('Open in {0}', serverName)) + icon('open_in_new') + '</a>'
                : '') +
            '<button type="button" class="jsr-discover-nav" data-step="-1" aria-label="' + t('Scroll left') + '">' + icon('chevron_left') + '</button>' +
            '<button type="button" class="jsr-discover-nav" data-step="1" aria-label="' + t('Scroll right') + '">' + icon('chevron_right') + '</button>' +
            '</div>' +
            '<div class="jsr-discover-track padded-left padded-right">' +
            items.map(function (item) {
                return row.list === 'downloads' ? downloadCard(item) : discoverCard(item, client, serverId, serverName);
            }).join('') +
            '</div>';

        var track = section.querySelector('.jsr-discover-track');
        section.querySelectorAll('.jsr-discover-nav').forEach(function (btn) {
            btn.addEventListener('click', function () {
                track.scrollBy({ left: Number(btn.getAttribute('data-step')) * track.clientWidth * 0.8, behavior: 'smooth' });
            });
        });
        return section;
    }

    function posterUrl(itemId, tag) {
        var params = { maxHeight: 450, quality: 90 };
        if (tag) {
            params.tag = tag;
        }
        return apiClient().getUrl('Items/' + itemId + '/Images/Primary', params);
    }

    function discoverCard(item, client, serverId, serverName) {
        var img = posterUrl(item.itemId, item.imageTag);
        var href = '#/details?id=' + encodeURIComponent(item.itemId) + (serverId ? '&serverId=' + encodeURIComponent(serverId) : '');
        var name = item.title + (item.year ? ' (' + item.year + ')' : '');
        var label = (item.inLibrary ? t('{0}, in your library', name) : t('{0}, from {1}', name, serverName)) +
            (item.reason ? '. ' + item.reason : '');
        return '<a class="card overflowPortraitCard card-hoverable" href="' + escapeHtml(href) + '" title="' + escapeHtml(label) + '" aria-label="' + escapeHtml(label) + '">' +
            '<div class="cardBox cardBox-bottompadded">' +
            '<div class="cardScalable">' +
            '<div class="cardPadder cardPadder-overflowPortrait"></div>' +
            '<div class="cardImageContainer coveredImage cardContent">' +
            '<img class="jsr-card-img" loading="lazy" decoding="async" alt="" data-item="' + escapeHtml(item.itemId) + '" data-src="' + escapeHtml(img) + '" src="' + escapeHtml(img) + '">' +
            (item.inLibrary ? '<span class="jsr-card-flag" title="' + t('In your library') + '">' + icon('check') + '</span>' : '') +
            '</div></div>' +
            '<div class="cardText cardTextCentered cardText-first"><bdi>' + escapeHtml(item.title) + '</bdi></div>' +
            '<div class="cardText cardTextCentered cardText-secondary"><bdi>' + escapeHtml(item.reason || item.year || '') + '</bdi></div>' +
            '</div></a>';
    }

    // ---------------------------------------------------------------- request dialog

    function canRequestStatus(status) {
        return !status || status === STATUS.UNKNOWN || status === STATUS.DELETED;
    }

    function pill(status, download) {
        if (download) {
            var st = downloadState(download);
            return '<span class="jsr-pill jsr-pill-' + st.tone + '">' + escapeHtml(t(st.label)) + '</span>';
        }
        return STATUS_LABEL[status] ? '<span class="jsr-pill jsr-pill-' + status + '">' + escapeHtml(t(STATUS_LABEL[status])) + '</span>' : '';
    }

    // Time since a date: "45 min", "5 h", "3 days".
    function elapsed(value) {
        var since = value ? Date.parse(value) : NaN;
        if (isNaN(since)) {
            return '';
        }
        var minutes = Math.max(1, Math.round((Date.now() - since) / 60000));
        if (minutes < 60) {
            return t('{0} min', minutes);
        }
        var hours = Math.round(minutes / 60);
        return hours < 48 ? t('{0} h', hours) : t('{0} days', Math.round(hours / 24));
    }

    // Download progress and, for allowed users, the Remove button. Calls onRemoved() once it's gone.
    function downloadPanel(item, config, onRemoved, onError) {
        var d = item.download;
        var panel = document.createElement('div');
        var removable = item.status !== STATUS.PARTIAL;
        panel.innerHTML =
            '<div class="jsr-dl-head"><span class="jsr-dl-icon"></span><span class="jsr-dl-title"></span><span class="jsr-dl-age"></span></div>' +
            '<div class="jsr-dl-bar" role="progressbar" aria-valuemin="0" aria-valuemax="100"><span></span></div>' +
            '<div class="jsr-dl-text"></div>' +
            (config.canRemove
                ? '<div class="jsr-dl-actions"><button type="button" class="jsr-btn ' + (d.stale ? 'jsr-btn-danger' : '') + ' jsr-remove">' +
                  escapeHtml(t(removable ? 'Remove download' : 'Cancel requests')) + '</button>' +
                  '<span class="jsr-row-sub">' + escapeHtml(removable
                    ? t('Removes it from {0} and {1}, so it can be requested again.', item.mediaType === 'tv' ? 'Sonarr' : 'Radarr', config.serverName || 'Jellyseerr')
                    : t('Cancels the open season requests. Seasons already available are kept.')) + '</span></div>'
                : '');

        function render() {
            var st = downloadState(d);
            var ago = elapsed(d.since);
            var iconHtml = icon(st.icon);
            var iconHost = panel.querySelector('.jsr-dl-icon');
            panel.className = 'jsr-dl' + (d.stale ? ' jsr-stale' : '');
            if (iconHost.getAttribute('data-icon') !== st.icon) {
                iconHost.setAttribute('data-icon', st.icon);
                iconHost.innerHTML = iconHtml;
            }
            setText(panel.querySelector('.jsr-dl-title'), t(!d.stale && d.state === 'missing' ? 'Searching for a release' : st.label));
            setText(panel.querySelector('.jsr-dl-age'), ago ? t('Requested {0} ago', ago) : '');
            var bar = panel.querySelector('.jsr-dl-bar');
            bar.hidden = d.progress == null;
            if (d.progress != null) {
                bar.setAttribute('aria-valuenow', Math.floor(d.progress * 100));
                bar.firstChild.style.width = (d.progress * 100).toFixed(1) + '%';
            }
            var left = timeLeft(d);
            var size = d.size > 0 ? t('{0} of {1}', formatSize(d.size - d.sizeLeft), formatSize(d.size)) : '';
            setText(panel.querySelector('.jsr-dl-text'), d.state === 'downloading' && !d.stale
                ? [downloadPercent(d), size, left && t('{0} left', left)].filter(Boolean).join(' · ') || d.summary
                : d.summary);
        }

        // With a title: shows its new progress. Without: counts the time left down.
        panel.update = function (title) {
            if (title && !title.download) {
                panel.outerHTML = title.status === STATUS.AVAILABLE
                    ? notice('check_circle', t('Download finished. It\'s now in the library.'))
                    : notice('info', t('This download is no longer in progress.'));
                return false;
            }
            d = title ? title.download : d;
            render();
            return true;
        };
        render();

        var btn = panel.querySelector('.jsr-remove');
        if (btn) {
            var armed = false;
            var label = btn.textContent;
            var disarm = null;
            btn.addEventListener('click', function () {
                if (!armed) {
                    // Two-step: the first click only arms the button.
                    armed = true;
                    btn.textContent = t('Click again to confirm');
                    btn.classList.add('jsr-btn-danger');
                    disarm = setTimeout(function () {
                        armed = false;
                        btn.textContent = label;
                        btn.classList.toggle('jsr-btn-danger', !!d.stale);
                    }, 5000);
                    return;
                }
                clearTimeout(disarm);
                btn.disabled = true;
                btn.textContent = t('Removing…');
                api('POST', 'Remove', { mediaType: item.mediaType, tmdbId: item.id }).then(function (res) {
                    state.downloads = null;
                    state.discover = null;
                    state.recommendations = null;
                    state.seasonal = null;
                    state.requestable = {};
                    onRemoved(res && res.message ? res.message : t('Removed.'));
                }, function (err) {
                    armed = false;
                    btn.disabled = false;
                    btn.textContent = label;
                    onError(err.message);
                });
            });
        }
        return panel;
    }

    function notice(iconName, message) {
        return '<div class="jsr-notice">' + icon(iconName) + '<span>' + escapeHtml(message) + '</span></div>';
    }

    function formatRuntime(minutes) {
        if (!minutes) {
            return null;
        }
        var h = Math.floor(minutes / 60);
        var m = minutes % 60;
        return h ? h + 'h' + (m ? ' ' + m + 'm' : '') : m + 'm';
    }

    // Standard / 4K switch. Calls onChange('hd' | '4k').
    function qualitySwitch(initial, onChange) {
        var wrap = document.createElement('div');
        wrap.innerHTML = '<div class="jsr-field-label" id="jsr-quality-label">' + t('Quality') + '</div>' +
            '<div class="jsr-segment" role="radiogroup" aria-labelledby="jsr-quality-label">' +
            '<button type="button" role="radio" data-q="hd">' + t('Standard') + '</button>' +
            '<button type="button" role="radio" data-q="4k">4K</button>' +
            '</div>';
        var buttons = wrap.querySelectorAll('[data-q]');
        function select(q) {
            buttons.forEach(function (b) { b.setAttribute('aria-checked', String(b.getAttribute('data-q') === q)); });
        }
        buttons.forEach(function (b) {
            b.addEventListener('click', function () {
                var q = b.getAttribute('data-q');
                select(q);
                onChange(q);
            });
        });
        select(initial);
        return wrap;
    }

    function openDialog(item, preselectSeason) {
        if (!item) {
            return;
        }
        var config = state.config || {};
        var previousFocus = document.activeElement;
        var previousOverflow = document.documentElement.style.overflow;
        var publicUrl = config.publicUrl ? config.publicUrl + '/' + item.mediaType + '/' + item.id : null;

        var meta = [
            t(item.mediaType === 'tv' ? 'TV series' : 'Movie'),
            item.year,
            item.mediaType === 'movie' ? formatRuntime(item.runtimeMinutes) : null
        ].filter(Boolean).map(function (m) { return '<span>' + escapeHtml(m) + '</span>'; });
        if (item.rating) {
            meta.push('<span>' + icon('star') + formatNumber(Number(item.rating), 1) + '</span>');
        }

        var overlay = document.createElement('div');
        overlay.className = uiClass() + ' jsr-overlay';
        overlay.innerHTML =
            '<div class="jsr-dialog' + (item.backdropPath ? ' jsr-has-hero' : '') + '" role="dialog" aria-modal="true" aria-labelledby="jsr-dialog-title">' +
            (item.backdropPath ? '<div class="jsr-hero" aria-hidden="true"></div>' : '') +
            '<button type="button" class="jsr-close" aria-label="' + t('Close') + '">' + icon('close') + '</button>' +
            '<div class="jsr-head">' +
            (item.posterPath ? '<img class="jsr-poster" alt="" src="' + POSTER_BASE + escapeHtml(item.posterPath) + '">' : '') +
            '<div class="jsr-head-text">' +
            '<h2 id="jsr-dialog-title">' + escapeHtml(item.title) + '</h2>' +
            '<div class="jsr-meta">' + meta.join('') + '</div>' +
            '<div class="jsr-status-slot"></div>' +
            '</div></div>' +
            '<div class="jsr-scroll">' +
            (item.overview
                ? '<p class="jsr-overview">' + escapeHtml(item.overview) + '</p><button type="button" class="jsr-text-btn jsr-more" hidden>' + t('Read more') + '</button>'
                : '') +
            '<div class="jsr-body"></div>' +
            '<div class="jsr-error" role="alert" hidden>' + icon('error_outline') + '<span class="jsr-error-text"></span></div>' +
            '</div>' +
            '<div class="jsr-footer">' +
            (publicUrl ? '<a class="jsr-link" target="_blank" rel="noopener" href="' + escapeHtml(publicUrl) + '">' + escapeHtml(t('Open in {0}', config.serverName || 'Jellyseerr')) + icon('open_in_new') + '</a>' : '') +
            '<button type="button" class="jsr-btn jsr-btn-primary jsr-primary" hidden></button>' +
            '</div></div>';

        var dialog = overlay.querySelector('.jsr-dialog');
        var body = overlay.querySelector('.jsr-body');
        var statusSlot = overlay.querySelector('.jsr-status-slot');
        var errorBox = overlay.querySelector('.jsr-error');
        var primary = overlay.querySelector('.jsr-primary');
        var closeBtn = overlay.querySelector('.jsr-close');
        var onPrimary = null;
        var live = null;
        // False while the 4K side is shown: live progress is for the standard one.
        var showsStandard = function () { return true; };

        if (item.backdropPath) {
            overlay.querySelector('.jsr-hero').style.backgroundImage = 'url("' + BACKDROP_BASE + item.backdropPath.replace(/["\\]/g, '') + '")';
        }

        function focusables() {
            return Array.prototype.filter.call(
                dialog.querySelectorAll('button:not([disabled]), a[href], input:not([disabled])'),
                function (n) { return !n.hidden && n.getClientRects().length; });
        }

        function close() {
            if (state.dialog === live) {
                state.dialog = null;
            }
            document.removeEventListener('keydown', onKey, true);
            window.removeEventListener('hashchange', close);
            document.documentElement.style.overflow = previousOverflow;
            overlay.remove();
            if (previousFocus && previousFocus.focus && document.contains(previousFocus)) {
                previousFocus.focus();
            }
        }

        // Keep keyboard and TV-remote focus inside the dialog (Jellyfin's own navigation would move behind it).
        function onKey(e) {
            if (e.key === 'Escape' || e.key === 'Back' || e.key === 'GoBack' || e.key === 'BrowserBack') {
                e.preventDefault();
                e.stopPropagation();
                close();
                return;
            }
            var step = { Tab: e.shiftKey ? -1 : 1, ArrowDown: 1, ArrowRight: 1, ArrowUp: -1, ArrowLeft: -1 }[e.key];
            if (!step) {
                return;
            }
            var list = focusables();
            if (!list.length) {
                return;
            }
            e.preventDefault();
            e.stopPropagation();
            var index = list.indexOf(document.activeElement);
            var next = index < 0 ? (step > 0 ? 0 : list.length - 1) : (index + step + list.length) % list.length;
            list[next].focus();
        }

        function showError(message) {
            errorBox.querySelector('.jsr-error-text').textContent = message || '';
            errorBox.hidden = !message;
        }

        function setPrimary(label, enabled) {
            primary.hidden = !label;
            primary.textContent = label || '';
            primary.disabled = !enabled;
        }

        function focusInitial() {
            (primary.hidden || primary.disabled ? closeBtn : primary).focus();
        }

        overlay.addEventListener('click', function (e) {
            if (e.target === overlay) {
                close();
            }
        });
        closeBtn.addEventListener('click', close);
        primary.addEventListener('click', function () {
            if (onPrimary && !primary.disabled) {
                onPrimary();
            }
        });
        document.addEventListener('keydown', onKey, true);
        window.addEventListener('hashchange', close);
        document.documentElement.style.overflow = 'hidden';
        document.body.appendChild(overlay);

        var overview = overlay.querySelector('.jsr-overview');
        var more = overlay.querySelector('.jsr-more');
        if (overview && overview.scrollHeight > overview.clientHeight + 1) {
            more.hidden = false;
            more.addEventListener('click', function () {
                overview.classList.add('jsr-open');
                more.remove();
                overview.setAttribute('tabindex', '-1');
                overview.focus();
            });
        }

        if (item.download) {
            var panel = downloadPanel(item, config, function (message) {
                toast(item.title + ': ' + message);
                close();
                setTimeout(function () { window.location.reload(); }, 900);
            }, showError);
            body.appendChild(panel);
            live = {
                mediaType: item.mediaType,
                tmdbId: item.id,
                update: function (title) {
                    if (!document.contains(panel) || !panel.update(title)) {
                        state.dialog = null;
                    } else if (title) {
                        // Keeps the status and buttons below in step.
                        item.download = title.download;
                        if (statusSlot.firstChild && statusSlot.firstChild.classList.contains('jsr-pill') && showsStandard()) {
                            statusSlot.innerHTML = pill(item.status, item.download);
                        }
                    }
                }
            };
            state.dialog = live;
        }

        if (!config.canRequest) {
            statusSlot.innerHTML = pill(item.status, item.download);
            body.innerHTML = notice('link_off', config.reason || t('Your account can\'t request from Jellyseerr. Ask your server admin.'));
            focusInitial();
            return;
        }

        // Child mode: titles above the account's age limit can't be requested.
        if (item.notAllowedReason) {
            statusSlot.innerHTML = pill(item.status, item.download);
            body.innerHTML = notice('child_care', item.notAllowedReason);
            focusInitial();
            return;
        }

        // After a request, reload so Jellyfin's page shows the new status and poster badge.
        function refreshPage() {
            setTimeout(function () { window.location.reload(); }, 900);
        }

        function submit(payload, restore) {
            var controls = dialog.querySelectorAll('button, input');
            controls.forEach(function (c) { c.disabled = true; });
            closeBtn.disabled = false;
            primary.textContent = t('Requesting…');
            showError('');
            api('POST', 'Request', payload).then(function (res) {
                toast(item.title + ': ' + (res && res.message ? res.message : t('Request submitted.')));
                close();
                refreshPage();
            }, function (err) {
                controls.forEach(function (c) { c.disabled = false; });
                restore();
                showError(err.message);
            });
        }

        if (item.mediaType === 'movie') {
            var movieQuality = !canRequestStatus(item.status) && config.enable4K && canRequestStatus(item.status4K) ? '4k' : 'hd';

            showsStandard = function () { return movieQuality !== '4k'; };
            var updateMovie = function () {
                var st = movieQuality === '4k' ? item.status4K : item.status;
                var ok = canRequestStatus(st);
                statusSlot.innerHTML = pill(st, movieQuality === '4k' ? null : item.download);
                setPrimary(t(ok ? (movieQuality === '4k' ? 'Request in 4K' : 'Request') : ((movieQuality !== '4k' && item.download && downloadState(item.download).label) || DONE_LABEL[st] || 'Request')), ok);
            };

            onPrimary = function () {
                submit({ mediaType: 'movie', tmdbId: item.id, is4K: movieQuality === '4k' }, updateMovie);
            };

            if (config.enable4K) {
                body.appendChild(qualitySwitch(movieQuality, function (q) {
                    movieQuality = q;
                    showError('');
                    updateMovie();
                }));
            }
            updateMovie();
            focusInitial();
            return;
        }

        // TV: load seasons and let the user pick.
        statusSlot.innerHTML = pill(item.status, item.download);
        var switchHost = document.createElement('div');
        var listHost = document.createElement('div');
        body.appendChild(switchHost);
        body.appendChild(listHost);
        listHost.innerHTML = '<div class="jsr-list" aria-busy="true" aria-label="' + t('Loading seasons') + '">' +
            '<div class="jsr-skel"></div><div class="jsr-skel"></div><div class="jsr-skel"></div></div>';
        closeBtn.focus();

        api('GET', 'Tv/' + item.id).then(function (tv) {
            if (!document.contains(overlay)) {
                return;
            }
            var seasons = (tv && tv.seasons) || [];
            var quality = 'hd';
            var selected = {};

            showsStandard = function () { return quality !== '4k'; };

            function seasonStatus(s) {
                return quality === '4k' ? s.status4K : s.status;
            }

            function requestable() {
                return seasons.filter(function (s) { return canRequestStatus(seasonStatus(s)); });
            }

            function selectedNumbers() {
                return requestable().map(function (s) { return s.seasonNumber; }).filter(function (n) { return selected[n]; });
            }

            // Default: the season this page is about, otherwise everything still missing (same as the heart button).
            function resetSelection() {
                var open = requestable();
                selected = {};
                var only = open.filter(function (s) { return s.seasonNumber === preselectSeason; });
                (only.length ? only : open).forEach(function (s) { selected[s.seasonNumber] = true; });
            }

            function updatePrimary() {
                var open = requestable();
                var n = selectedNumbers().length;
                if (!open.length) {
                    setPrimary(null, false);
                    return;
                }
                var label = n === 0 ? 'Select a season'
                    : n === 1 ? 'Request 1 season'
                    : n === open.length ? 'Request all {0} seasons' : 'Request {0} seasons';
                setPrimary(t(label + (n && quality === '4k' ? ' in 4K' : ''), n), n > 0);
            }

            function render() {
                var open = requestable();
                if (!seasons.length) {
                    listHost.innerHTML = notice('info', t('Jellyseerr has no seasons for this show yet.'));
                    updatePrimary();
                    return;
                }

                var allOn = open.length > 0 && selectedNumbers().length === open.length;
                listHost.innerHTML =
                    (open.length ? '' : notice('check_circle', t('Every season is already requested or available' + (quality === '4k' ? ' in 4K.' : '.')))) +
                    '<div class="jsr-list-head" style="margin-top:' + (open.length ? '0' : '1em') + '">' +
                    '<span class="jsr-field-label" style="margin:0">' + t('Seasons') + '</span>' +
                    (open.length > 1 ? '<button type="button" class="jsr-text-btn jsr-toggle-all">' + t(allOn ? 'Clear' : 'Select all') + '</button>' : '') +
                    '</div>' +
                    '<div class="jsr-list">' +
                    seasons.map(function (s) {
                        var st = seasonStatus(s);
                        var name = '<span class="jsr-row-name">' + escapeHtml(!s.name || s.name === 'Season ' + s.seasonNumber ? t('Season {0}', s.seasonNumber) : s.name) + '</span>';
                        var eps = '<span class="jsr-row-sub">' + (s.episodeCount ? t(s.episodeCount > 1 ? '{0} episodes' : '1 episode', s.episodeCount) : '') + '</span>';
                        if (!canRequestStatus(st)) {
                            return '<div class="jsr-row jsr-row-locked">' + icon(st === STATUS.AVAILABLE ? 'check_circle' : 'schedule') + name + eps + pill(st) + '</div>';
                        }
                        var on = !!selected[s.seasonNumber];
                        return '<label class="jsr-row' + (on ? ' jsr-row-on' : '') + '">' +
                            '<input type="checkbox" value="' + s.seasonNumber + '"' + (on ? ' checked' : '') + '>' + name + eps + '<span></span></label>';
                    }).join('') +
                    '</div>';

                var toggleAll = listHost.querySelector('.jsr-toggle-all');
                if (toggleAll) {
                    toggleAll.addEventListener('click', function () {
                        var turnOn = selectedNumbers().length !== requestable().length;
                        requestable().forEach(function (s) { selected[s.seasonNumber] = turnOn; });
                        render();
                        listHost.querySelector('.jsr-toggle-all').focus();
                    });
                }
                listHost.querySelectorAll('input[value]').forEach(function (box) {
                    box.addEventListener('change', function () {
                        selected[box.value] = box.checked;
                        box.parentNode.classList.toggle('jsr-row-on', box.checked);
                        if (toggleAll) {
                            toggleAll.textContent = t(selectedNumbers().length === requestable().length ? 'Clear' : 'Select all');
                        }
                        updatePrimary();
                    });
                });
                updatePrimary();
            }

            onPrimary = function () {
                var numbers = selectedNumbers();
                if (numbers.length) {
                    submit({ mediaType: 'tv', tmdbId: item.id, seasons: numbers, is4K: quality === '4k' }, updatePrimary);
                }
            };

            if (config.enable4K) {
                switchHost.appendChild(qualitySwitch(quality, function (q) {
                    quality = q;
                    statusSlot.innerHTML = q === '4k' ? pill(item.status4K) : pill(item.status, item.download);
                    showError('');
                    resetSelection();
                    render();
                }));
            }

            resetSelection();
            render();
            focusInitial();
        }, function (err) {
            listHost.innerHTML = '';
            showError(t('Could not load seasons: {0}', err.message));
        });
    }

    // ---------------------------------------------------------------- bootstrap

    injectStyles();
    setInterval(tick, 700);
    window.addEventListener('hashchange', tick);
    window.addEventListener('popstate', tick);
})();
