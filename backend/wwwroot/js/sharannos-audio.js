/**
 * SharannOS Global Ambient Music Engine
 * Audio Track: /audio/leberch-soft-piano-589658.mp3 (Supplied Master Track)
 * 
 * Provides continuous, synchronized ambient music across the entire SharannOS session:
 * Login -> Command Center -> Front Desk -> Housekeeping -> Dining -> and all submodules.
 * 
 * Complies with browser autoplay policies via transparent first-interaction unlock.
 * Persists playback time and mute preference across page navigations.
 */

(function () {
    "use strict";

    var AUDIO_SRC = "/audio/leberch-soft-piano-589658.mp3";
    var STORAGE_MUTED_KEY = "sharannos_music_muted";
    var STORAGE_TIME_KEY = "sharannos_music_pos";
    var STORAGE_TS_KEY = "sharannos_music_ts";
    var AMBIENT_VOLUME = 0.28; // Comfortable luxury background level

    var audio = null;
    var isInitialized = false;

    function getMutedPref() {
        var stored = localStorage.getItem(STORAGE_MUTED_KEY);
        if (stored === null) {
            return false; // Default: unmuted (playing mood music)
        }
        return stored === "true";
    }

    function setMutedPref(val) {
        localStorage.setItem(STORAGE_MUTED_KEY, val ? "true" : "false");
    }

    function getSavedPosition() {
        try {
            var pos = parseFloat(localStorage.getItem(STORAGE_TIME_KEY) || "0");
            var ts = parseInt(localStorage.getItem(STORAGE_TS_KEY) || "0", 10);
            if (pos > 0 && ts > 0) {
                var elapsed = (Date.now() - ts) / 1000;
                // If navigation was fast (within 45s), calculate continuous position
                if (elapsed > 0 && elapsed < 45 && !getMutedPref()) {
                    return pos + elapsed;
                }
                return pos;
            }
        } catch (e) {}
        return 0;
    }

    function savePosition() {
        try {
            if (audio && !isNaN(audio.currentTime)) {
                localStorage.setItem(STORAGE_TIME_KEY, audio.currentTime.toString());
                localStorage.setItem(STORAGE_TS_KEY, Date.now().toString());
            }
        } catch (e) {}
    }

    function createAudio() {
        if (audio) return audio;

        audio = new Audio();
        audio.id = "sharannosGlobalAudio";
        audio.src = AUDIO_SRC;
        audio.loop = true;
        audio.preload = "auto";
        audio.volume = AMBIENT_VOLUME;
        audio.muted = getMutedPref();

        // Resume at saved position once duration / metadata available
        var initialPos = getSavedPosition();
        if (initialPos > 0) {
            audio.addEventListener("loadedmetadata", function onMeta() {
                try {
                    if (audio.duration && initialPos < audio.duration) {
                        audio.currentTime = initialPos;
                    } else if (audio.duration && initialPos >= audio.duration) {
                        audio.currentTime = initialPos % audio.duration;
                    } else {
                        audio.currentTime = initialPos;
                    }
                } catch (e) {}
                audio.removeEventListener("loadedmetadata", onMeta);
            });
        }

        // Throttle saving current position every 1.2 seconds
        var lastSaved = 0;
        audio.addEventListener("timeupdate", function () {
            var now = Date.now();
            if (now - lastSaved > 1200) {
                lastSaved = now;
                savePosition();
            }
        });

        // Persist position when page unloads
        window.addEventListener("beforeunload", savePosition);
        window.addEventListener("pagehide", savePosition);

        return audio;
    }

    // Try starting audio; if blocked by browser autoplay restrictions, queue on first interaction
    function playAudioSafe() {
        if (!audio) createAudio();
        
        var isMuted = getMutedPref();
        audio.muted = isMuted;

        var playPromise = audio.play();
        if (playPromise !== undefined) {
            playPromise.then(function () {
                updateAllUI();
            }).catch(function (err) {
                // Autoplay was prevented by browser policy.
                // Attach transparent one-time listeners for first user interaction.
                function onFirstUserGesture() {
                    if (audio && audio.paused) {
                        audio.play().then(function () {
                            updateAllUI();
                        }).catch(function () {});
                    }
                    window.removeEventListener("pointerdown", onFirstUserGesture, true);
                    window.removeEventListener("keydown", onFirstUserGesture, true);
                    window.removeEventListener("click", onFirstUserGesture, true);
                    window.removeEventListener("touchstart", onFirstUserGesture, true);
                }

                window.addEventListener("pointerdown", onFirstUserGesture, true);
                window.addEventListener("keydown", onFirstUserGesture, true);
                window.addEventListener("click", onFirstUserGesture, true);
                window.addEventListener("touchstart", onFirstUserGesture, true);
                updateAllUI();
            });
        }
    }

    function toggleMute() {
        if (!audio) createAudio();

        if (audio.paused) {
            // If currently paused (e.g. initial unlock pending), start unmuted
            audio.muted = false;
            setMutedPref(false);
            audio.play().catch(function () {});
        } else {
            audio.muted = !audio.muted;
            setMutedPref(audio.muted);
        }

        savePosition();
        updateAllUI();
    }

    // UI Updates
    function updateAllUI() {
        var isMuted = audio ? audio.muted : getMutedPref();
        var isPlaying = audio ? (!audio.paused && !audio.muted) : false;

        // 1. Minimal Login Music Control
        var loginBtn = document.getElementById("btnSoundToggle");
        if (loginBtn) {
            loginBtn.setAttribute("aria-label", isMuted ? "Unmute background music" : "Mute background music");
            loginBtn.setAttribute("title", isMuted ? "Unmute background music" : "Mute background music");
            
            if (isMuted) {
                loginBtn.classList.add("is-muted");
                loginBtn.classList.remove("is-playing");
            } else {
                loginBtn.classList.remove("is-muted");
                loginBtn.classList.add("is-playing");
            }

            var iconWrap = loginBtn.querySelector(".sh-music-icon");
            if (iconWrap) {
                if (isMuted) {
                    // Speaker with slash line
                    iconWrap.innerHTML = '<svg viewBox="0 0 24 24"><polygon points="11 5 6 9 2 9 2 15 6 15 11 19 11 5"></polygon><line x1="23" y1="9" x2="17" y2="15"></line><line x1="17" y1="9" x2="23" y2="15"></line></svg>';
                } else {
                    // Clean speaker with subtle sound wave
                    iconWrap.innerHTML = '<svg viewBox="0 0 24 24"><polygon points="11 5 6 9 2 9 2 15 6 15 11 19 11 5"></polygon><path d="M15.54 8.46a5 5 0 0 1 0 7.07"></path><path d="M19.07 4.93a10 10 0 0 1 0 14.14"></path></svg>';
                }
            }

            var tagline = loginBtn.querySelector(".sh-music-tagline");
            if (tagline && !tagline.textContent.trim()) {
                tagline.textContent = "set the mood";
            }
        }

        // 2. Masthead Music Control in Authenticated Shell
        var mastheadBtn = document.getElementById("shMastheadMusicToggle");
        if (mastheadBtn) {
            mastheadBtn.setAttribute("aria-label", isMuted ? "Unmute background music" : "Mute background music");
            mastheadBtn.setAttribute("title", isMuted ? "Unmute ambient piano" : "Mute ambient piano (Leberch)");

            if (isMuted) {
                mastheadBtn.classList.add("is-muted");
                mastheadBtn.classList.remove("is-playing");
            } else {
                mastheadBtn.classList.remove("is-muted");
                mastheadBtn.classList.add("is-playing");
            }

            var mastheadIcon = mastheadBtn.querySelector(".sh-music-icon-wrap");
            if (mastheadIcon) {
                if (isMuted) {
                    mastheadIcon.innerHTML = '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><polygon points="11 5 6 9 2 9 2 15 6 15 11 19 11 5"></polygon><line x1="23" y1="9" x2="17" y2="15"></line><line x1="17" y1="9" x2="23" y2="15"></line></svg>';
                } else {
                    mastheadIcon.innerHTML = '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><polygon points="11 5 6 9 2 9 2 15 6 15 11 19 11 5"></polygon><path d="M15.54 8.46a5 5 0 0 1 0 7.07" class="sh-sound-wave"></path><path d="M19.07 4.93a10 10 0 0 1 0 14.14" class="sh-sound-wave"></path></svg>';
                }
            }
        }
    }

    function init() {
        if (isInitialized) return;
        isInitialized = true;

        createAudio();
        playAudioSafe();

        // Bind clicks on any music buttons in DOM
        document.addEventListener("click", function (e) {
            var target = e.target.closest("#btnSoundToggle, #shMastheadMusicToggle, [data-sh-music-toggle]");
            if (target) {
                e.preventDefault();
                e.stopPropagation();
                toggleMute();
            }
        });

        // Listen to storage changes from other tabs
        window.addEventListener("storage", function (e) {
            if (e.key === STORAGE_MUTED_KEY && audio) {
                audio.muted = (e.newValue === "true");
                updateAllUI();
            }
        });

        // Initial UI render
        if (document.readyState === "loading") {
            document.addEventListener("DOMContentLoaded", updateAllUI);
        } else {
            updateAllUI();
        }
    }

    // Public API
    window.SharannOSAudio = {
        init: init,
        toggleMute: toggleMute,
        isMuted: getMutedPref,
        getAudio: function () { return audio; }
    };

    // Auto-bootstrap
    init();
})();
