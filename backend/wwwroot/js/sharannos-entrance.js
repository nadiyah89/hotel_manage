/**
 * SHARANNOS MASTER CINEMATIC ARRIVAL & AUTHENTICATION ENGINE
 * Luxury Hotel Arrival: Water Ripples, Lantern Flicker, Petal Drift,
 * Realistic Doorman Namaste, Subtle Guest Movement, Ambient Audio,
 * and Authoritative Form Processing.
 */

(function () {
    "use strict";

    // -------------------------------------------------------------
    // 1. STATE & STORAGE INITIALIZATION
    // -------------------------------------------------------------
    var motionMode = localStorage.getItem("sharannos_motion_mode") || "full";
    var soundEnabled = localStorage.getItem("sharannos_sound_enabled") === "true";
    var storedSoundVolume = localStorage.getItem("sharannos_sound_vol");
    var soundVolume = parseFloat(storedSoundVolume || "0.65");
    if (!storedSoundVolume || soundVolume < 0.45) {
        soundVolume = 0.65;
        localStorage.setItem("sharannos_sound_vol", "0.65");
    }

    var isTabActive = !document.hidden;
    var destinationUrl = null;
    var transitionTimers = [];

    // Check system prefers-reduced-motion
    if (window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches) {
        motionMode = "reduced";
    }

    var stage = document.getElementById("cinematicStage");
    var loginPanel = document.getElementById("loginPanel");
    var btnSubmit = document.getElementById("btnLoginSubmit");
    var btnSkip = document.getElementById("btnSkipTransition");
    var alertBox = document.getElementById("login_alert");
    var alertText = document.getElementById("login_alert_text");
    var loginForm = document.getElementById("loginForm");
    var btnTogglePassword = document.getElementById("btnTogglePassword");
    var passwordInput = document.getElementById("Password");
    var soundToggleBtn = document.getElementById("btnSoundToggle");
    var soundVolumeSlider = document.getElementById("soundVolumeSlider");
    var modeSelectBtn = document.getElementById("btnModeToggle");

    // -------------------------------------------------------------
    // 2. CANVAS AMBIENT MOTION (Water Ripples, Lantern Glow, Petals)
    // -------------------------------------------------------------
    var canvas = document.getElementById("arrivalCanvas");
    var ctx = canvas ? canvas.getContext("2d") : null;
    var animFrameId = null;

    function resizeCanvas() {
        if (!canvas) return;
        var rect = canvas.parentElement.getBoundingClientRect();
        canvas.width = rect.width;
        canvas.height = rect.height;
    }

    var ripplePhase = 0;

    function drawAmbientScene() {
        if (!ctx || !isTabActive || motionMode === "instant" || motionMode === "reduced") {
            animFrameId = requestAnimationFrame(drawAmbientScene);
            return;
        }

        ctx.clearRect(0, 0, canvas.width, canvas.height);

        var w = canvas.width;
        var h = canvas.height;
        var poolTop = h * 0.72;

        ripplePhase += 0.02;

        // Subtle, restrained water surface shimmer in foreground pool only
        ctx.lineWidth = 1.0;
        for (var i = 0; i < 3; i++) {
            var yPos = poolTop + 40 + i * 32;
            if (yPos > h) break;
            var alpha = 0.04 + Math.sin(ripplePhase + i * 1.5) * 0.02;
            ctx.strokeStyle = "rgba(232, 200, 138, " + alpha + ")";
            ctx.beginPath();
            ctx.moveTo(0, yPos);
            for (var x = 0; x <= w; x += 20) {
                var wave = Math.sin(x * 0.012 + ripplePhase + i) * 1.5;
                ctx.lineTo(x, yPos + wave);
            }
            ctx.stroke();
        }

        animFrameId = requestAnimationFrame(drawAmbientScene);
    }

    if (canvas) {
        window.addEventListener("resize", resizeCanvas);
        resizeCanvas();
        animFrameId = requestAnimationFrame(drawAmbientScene);
    }

    // Tab visibility handling: pause canvas when tab hidden
    document.addEventListener("visibilitychange", function () {
        isTabActive = !document.hidden;
        if (isTabActive && soundEnabled && window.SharannOSAudio && typeof window.SharannOSAudio.resume === "function") {
            window.SharannOSAudio.resume();
        }
    });

    // -------------------------------------------------------------
    // 4. GLOBAL AMBIENT AUDIO INTEGRATION
    // Delegated to window.SharannOSAudio (/js/sharannos-audio.js)
    // -------------------------------------------------------------
    if (window.SharannOSAudio) {
        window.SharannOSAudio.init();
    }

    // -------------------------------------------------------------
    // 5. MOTION MODE SELECTOR (Full / Reduced / Instant)
    // -------------------------------------------------------------
    function updateMotionModeUI() {
        if (!modeSelectBtn) return;
        var label = modeSelectBtn.querySelector(".sh-mode-label");
        if (label) {
            label.textContent = motionMode === "instant" ? "Instant" : (motionMode === "reduced" ? "Reduced" : "Full Motion");
        }
        if (stage) {
            stage.classList.remove("mode-instant", "mode-reduced", "mode-full");
            stage.classList.add("mode-" + motionMode);
        }
    }

    if (modeSelectBtn) {
        modeSelectBtn.addEventListener("click", function (e) {
            e.stopPropagation();
            if (motionMode === "full") motionMode = "reduced";
            else if (motionMode === "reduced") motionMode = "instant";
            else motionMode = "full";

            localStorage.setItem("sharannos_motion_mode", motionMode);
            updateMotionModeUI();
        });
    }
    updateMotionModeUI();

    // -------------------------------------------------------------
    // 6. FORM INTERACTIONS & AUTHORITATIVE AUTHENTICATION
    // -------------------------------------------------------------
    function clearAllTimers() {
        transitionTimers.forEach(function (t) { clearTimeout(t); });
        transitionTimers = [];
    }

    function triggerImmediateNavigation() {
        if (destinationUrl) {
            clearAllTimers();
            window.location.href = destinationUrl;
        }
    }

    // Password Visibility Toggle
    if (btnTogglePassword && passwordInput) {
        btnTogglePassword.addEventListener("click", function () {
            var isPass = passwordInput.getAttribute("type") === "password";
            passwordInput.setAttribute("type", isPass ? "text" : "password");
            btnTogglePassword.style.color = isPass ? "#590817" : "#8E8478";
            btnTogglePassword.setAttribute("aria-label", isPass ? "Hide password" : "Show password");
        });
    }

    // Skip Button & Esc Key
    if (btnSkip) {
        btnSkip.addEventListener("click", triggerImmediateNavigation);
    }
    document.addEventListener("keydown", function (e) {
        if (e.key === "Escape" && destinationUrl) {
            triggerImmediateNavigation();
        }
    });

    // Semantic Form Submission via AJAX to /AdminAuth/Authenticate
    if (loginForm) {
        loginForm.addEventListener("submit", function (e) {
            e.preventDefault();
            if (alertBox) alertBox.style.display = "none";

            var emailVal = (document.getElementById("Email") ? document.getElementById("Email").value : "").trim();
            var passVal = (document.getElementById("Password") ? document.getElementById("Password").value : "");

            if (!emailVal) {
                if (alertText) alertText.textContent = "Please enter your staff email address.";
                if (alertBox) alertBox.style.display = "flex";
                var emailInput = document.getElementById("Email");
                if (emailInput) emailInput.focus();
                return;
            }

            if (!passVal) {
                if (alertText) alertText.textContent = "Please enter your password.";
                if (alertBox) alertBox.style.display = "flex";
                var pInput = document.getElementById("Password");
                if (pInput) pInput.focus();
                return;
            }

            // Step 1: Button enters submitting state
            if (btnSubmit) {
                btnSubmit.classList.add("is-submitting");
                btnSubmit.disabled = true;
                var labelSpan = btnSubmit.querySelector(".sh-btn-label");
                if (labelSpan) labelSpan.textContent = "Authenticating...";
            }

            // Step 2: Post to authoritative backend
            var formData = new FormData(loginForm);

            fetch("/AdminAuth/Authenticate", {
                method: "POST",
                body: new URLSearchParams(formData),
                headers: {
                    "X-Requested-With": "XMLHttpRequest"
                }
            })
            .then(function (response) { return response.json(); })
            .then(function (res) {
                if (res.status === 200) {
                    destinationUrl = (res.redirectUrl && res.redirectUrl !== "/") ? res.redirectUrl : "/Dashboard";

                    if (btnSubmit) {
                        btnSubmit.classList.remove("is-submitting");
                        btnSubmit.classList.add("is-success");
                        var labelSpan = btnSubmit.querySelector(".sh-btn-label");
                        if (labelSpan) labelSpan.textContent = "Access Granted ✓";
                        var arrowSpan = btnSubmit.querySelector(".sh-btn-arrow");
                        if (arrowSpan) arrowSpan.style.display = "none";
                    }

                    if (btnSkip) btnSkip.style.display = "flex";

                    // If reduced-motion or instant mode: navigate immediately
                    if (motionMode === "instant" || motionMode === "reduced") {
                        setTimeout(triggerImmediateNavigation, 80);
                        return;
                    }

                    // Cinematic push transition
                    if (stage) {
                        stage.classList.add("sh-arrival-push");
                    }
                    if (loginPanel) {
                        loginPanel.style.opacity = "0";
                        loginPanel.style.transform = "translateY(16px) scale(0.96)";
                        loginPanel.style.transition = "opacity 300ms ease, transform 300ms ease";
                    }

                    transitionTimers.push(setTimeout(function () {
                        triggerImmediateNavigation();
                    }, 350));

                } else {
                    if (btnSubmit) {
                        btnSubmit.classList.remove("is-submitting");
                        btnSubmit.disabled = false;
                        var labelSpan = btnSubmit.querySelector(".sh-btn-label");
                        if (labelSpan) labelSpan.textContent = "Enter SharannOS";
                    }
                    var errMsg = res.message || "Invalid credentials. Please verify your email and password.";
                    if (alertText) alertText.textContent = errMsg;
                    if (alertBox) alertBox.style.display = "flex";

                    // Tactile error feedback
                    if (loginPanel) {
                        loginPanel.style.transform = "translateX(6px)";
                        setTimeout(function () { loginPanel.style.transform = "translateX(-6px)"; }, 80);
                        setTimeout(function () { loginPanel.style.transform = "translateX(3px)"; }, 160);
                        setTimeout(function () { loginPanel.style.transform = "none"; }, 240);
                    }
                }
            })
            .catch(function () {
                if (btnSubmit) {
                    btnSubmit.classList.remove("is-submitting");
                    btnSubmit.disabled = false;
                    var labelSpan = btnSubmit.querySelector(".sh-btn-label");
                    if (labelSpan) labelSpan.textContent = "Enter SharannOS";
                }
                if (alertText) alertText.textContent = "Unable to reach hotel authority. Please try again.";
                if (alertBox) alertBox.style.display = "flex";
            });
        });
    }

    // -------------------------------------------------------------
    // 7. INSPECTION PARAMETERS (FOR DIRECT STATE SCREENSHOTS)
    // -------------------------------------------------------------
    var urlParams = new URLSearchParams(window.location.search);
    var testState = urlParams.get("state");

    if (testState === "error") {
        if (alertText) alertText.textContent = "Invalid credentials. Please verify your email and password.";
        if (alertBox) alertBox.style.display = "flex";
        var eField = document.getElementById("Email");
        var pField = document.getElementById("Password");
        if (eField) eField.value = "staff@hotelpalace.com";
        if (pField) pField.value = "wrongpassword";
    } else if (testState === "success") {
        if (btnSubmit) {
            btnSubmit.classList.add("is-success");
            var labelSpan = btnSubmit.querySelector(".sh-btn-label");
            if (labelSpan) labelSpan.textContent = "Access Granted ✓";
            var arrowSpan = btnSubmit.querySelector(".sh-btn-arrow");
            if (arrowSpan) arrowSpan.style.display = "none";
        }
        var eField = document.getElementById("Email");
        var pField = document.getElementById("Password");
        if (eField) eField.value = "biplabchakrabarty18@gmail.com";
        if (pField) pField.value = "••••••••••••";
    } else if (testState === "transition") {
        if (stage) stage.classList.add("sh-arrival-push");
        if (btnSubmit) {
            btnSubmit.classList.add("is-success");
            var labelSpan = btnSubmit.querySelector(".sh-btn-label");
            if (labelSpan) labelSpan.textContent = "Access Granted ✓";
        }
    } else if (testState === "reduced") {
        motionMode = "reduced";
        updateMotionModeUI();
    } else if (testState === "sound-on") {
        soundEnabled = true;
        updateSoundUI();
    } else if (testState === "sound-off") {
        soundEnabled = false;
        updateSoundUI();
    } else if (testState === "doorman-namaste") {
        if (doorman) {
            doorman.classList.add("posture-ready", "hands-namaste", "namaste-hold");
        }
    } else if (testState === "focus") {
        var eField = document.getElementById("Email");
        if (eField) {
            eField.focus();
            eField.value = "concierge@hotelpalace.com";
        }
    }

})();
