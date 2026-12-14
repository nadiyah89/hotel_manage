/**
 * SHARANN — PUBLIC DIGITAL EXPERIENCE CLIENT ENGINE
 * Restrained, elegant, non-gimmick interactions:
 * - Illustrative 360° Panorama Viewer with compact, non-intrusive controls
 * - Illustrative 3D Spatial Zone Preview
 * - Fullscreen Photography Lightbox & Category Filtering
 * - Smooth Header Scroll States & Mobile Drawer
 */

(function () {
    "use strict";

    const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;

    // ==========================================================================
    // 1. HEADER SCROLL STATE
    // ==========================================================================
    const header = document.getElementById("palaceHeader");
    if (header) {
        window.addEventListener("scroll", () => {
            if (window.scrollY > 30) {
                header.classList.add("scrolled");
            } else {
                header.classList.remove("scrolled");
            }
        }, { passive: true });
    }

    // Mobile Navigation Drawer Toggle
    const mobileBtn = document.getElementById("palaceMobileNavBtn");
    const mobileDrawer = document.getElementById("palaceMobileDrawer");
    const mobileClose = document.getElementById("palaceMobileDrawerClose");

    if (mobileBtn && mobileDrawer) {
        mobileBtn.addEventListener("click", () => {
            mobileDrawer.classList.add("is-open");
            mobileBtn.setAttribute("aria-expanded", "true");
            document.body.style.overflow = "hidden";
        });

        const closeDrawer = () => {
            mobileDrawer.classList.remove("is-open");
            mobileBtn.setAttribute("aria-expanded", "false");
            document.body.style.overflow = "";
        };

        if (mobileClose) mobileClose.addEventListener("click", closeDrawer);
        mobileDrawer.addEventListener("click", (e) => {
            if (e.target === mobileDrawer) closeDrawer();
        });
        document.addEventListener("keydown", (e) => {
            if (e.key === "Escape" && mobileDrawer.classList.contains("is-open")) closeDrawer();
        });
    }

    // ==========================================================================
    // 2. HERO SLIDESHOW (Subtle, non-blocking crossfade)
    // ==========================================================================
    const heroMedia = document.querySelector(".sp-hero-cinematic__media");
    if (heroMedia && !reducedMotion) {
        const images = Array.from(heroMedia.querySelectorAll("img"));
        if (images.length > 1) {
            let activeIdx = 0;
            images[0].classList.add("is-active");
            setInterval(() => {
                images[activeIdx].classList.remove("is-active");
                activeIdx = (activeIdx + 1) % images.length;
                images[activeIdx].classList.add("is-active");
            }, 5500);
        }
    }

    // ==========================================================================
    // 3. ILLUSTRATIVE 360° PANORAMA VIEWER (Compact, Restrained HUD)
    // ==========================================================================
    class Palace360Viewer {
        constructor(container) {
            this.container = container;
            this.canvas = container.querySelector(".sp-360-canvas");
            if (!this.canvas) return;
            this.ctx = this.canvas.getContext("2d");

            this.yaw = 0;
            this.pitch = 0;
            this.fov = 75;

            this.targetYaw = 0;
            this.targetPitch = 0;
            this.targetFov = 75;

            this.isDragging = false;
            this.lastX = 0;
            this.lastY = 0;

            this.scenes = {
                Bedroom: { src: "/uploads/palace/public/sharann-suite-bedroom.png", name: "Bedroom Area" },
                Living: { src: "/uploads/palace/public/sharann-suite-lounge.png", name: "Living Area" },
                Bath: { src: "/uploads/palace/public/sharann-marble-bath.png", name: "Bath Area" },
                View: { src: "/uploads/palace/public/sharann-terrace-breakfast.png", name: "Balcony / View" }
            };

            this.currentSceneKey = "Bedroom";
            this.loadedImages = {};
            this.activeImage = null;

            this.initEvents();
            this.loadScene("Bedroom");
            this.renderLoop();
        }

        loadScene(key) {
            if (!this.scenes[key]) return;
            this.currentSceneKey = key;
            const scene = this.scenes[key];

            const btns = this.container.querySelectorAll("[data-scene]");
            btns.forEach(b => b.classList.toggle("is-active", b.getAttribute("data-scene") === key));

            if (this.loadedImages[key]) {
                this.activeImage = this.loadedImages[key];
            } else {
                const img = new Image();
                img.src = scene.src;
                img.onload = () => {
                    this.loadedImages[key] = img;
                    if (this.currentSceneKey === key) {
                        this.activeImage = img;
                    }
                };
            }
        }

        initEvents() {
            const c = this.canvas;

            const onDown = (x, y) => {
                this.isDragging = true;
                this.lastX = x;
                this.lastY = y;
            };

            const onMove = (x, y) => {
                if (!this.isDragging) return;
                const dx = x - this.lastX;
                const dy = y - this.lastY;
                this.lastX = x;
                this.lastY = y;

                this.targetYaw += dx * 0.22;
                this.targetPitch -= dy * 0.22;
                this.targetPitch = Math.max(-38, Math.min(38, this.targetPitch));
            };

            const onUp = () => { this.isDragging = false; };

            c.addEventListener("mousedown", (e) => onDown(e.clientX, e.clientY));
            window.addEventListener("mousemove", (e) => onMove(e.clientX, e.clientY));
            window.addEventListener("mouseup", onUp);

            c.addEventListener("touchstart", (e) => {
                if (e.touches.length === 1) onDown(e.touches[0].clientX, e.touches[0].clientY);
            }, { passive: true });

            window.addEventListener("touchmove", (e) => {
                if (e.touches.length === 1) onMove(e.touches[0].clientX, e.touches[0].clientY);
            }, { passive: true });

            window.addEventListener("touchend", onUp);

            c.addEventListener("wheel", (e) => {
                e.preventDefault();
                this.targetFov += e.deltaY * 0.05;
                this.targetFov = Math.max(50, Math.min(88, this.targetFov));
            }, { passive: false });

            const fsBtn = this.container.querySelector("[data-tool='fullscreen']");
            if (fsBtn) {
                fsBtn.addEventListener("click", () => {
                    if (!document.fullscreenElement) {
                        this.container.requestFullscreen?.() || this.container.webkitRequestFullscreen?.();
                    } else {
                        document.exitFullscreen?.() || document.webkitExitFullscreen?.();
                    }
                });
            }

            const sceneBtns = this.container.querySelectorAll("[data-scene]");
            sceneBtns.forEach(btn => {
                btn.addEventListener("click", () => {
                    this.loadScene(btn.getAttribute("data-scene"));
                });
            });

            window.addEventListener("resize", () => this.resize(), { passive: true });
            this.resize();
        }

        resize() {
            this.canvas.width = this.canvas.offsetWidth;
            this.canvas.height = this.canvas.offsetHeight;
        }

        renderLoop() {
            this.yaw += (this.targetYaw - this.yaw) * 0.12;
            this.pitch += (this.targetPitch - this.pitch) * 0.12;
            this.fov += (this.targetFov - this.fov) * 0.12;

            this.draw();
            requestAnimationFrame(() => this.renderLoop());
        }

        draw() {
            const ctx = this.ctx;
            const w = this.canvas.width;
            const h = this.canvas.height;
            if (!w || !h) return;

            ctx.fillStyle = "#100E0D";
            ctx.fillRect(0, 0, w, h);

            if (!this.activeImage) return;

            const img = this.activeImage;
            const aspect = w / h;

            const normYaw = ((this.yaw % 360) + 360) % 360;
            const sx = (normYaw / 360) * img.width;
            const sy = (img.height * 0.25) + ((this.pitch / 90) * img.height * 0.25);
            const sw = (this.fov / 90) * (img.width * 0.5);
            const sh = sw / aspect;

            ctx.drawImage(img, sx, sy, sw, sh, 0, 0, w, h);
            if (sx + sw > img.width) {
                const overflow = (sx + sw) - img.width;
                const targetW = (overflow / sw) * w;
                ctx.drawImage(img, 0, sy, overflow, sh, w - targetW, 0, targetW, h);
            }
        }
    }

    document.querySelectorAll("[data-360-container]").forEach(el => new Palace360Viewer(el));

    // ==========================================================================
    // 4. ILLUSTRATIVE SPATIAL ROOM EXPLORER
    // ==========================================================================
    class PalaceSpatialExplorer {
        constructor(stage) {
            this.stage = stage;
            this.canvas = stage.querySelector(".sp-3d-canvas");
            if (!this.canvas) return;
            this.ctx = this.canvas.getContext("2d");

            this.zones = {
                chamber: { title: "Sleeping Chamber", desc: "Designed for deep rest with soft linen textures and calm morning daylight." },
                salon: { title: "Living Area", desc: "A quiet space for conversation, reading, and tea." },
                bath: { title: "Bath & Vanity", desc: "Spacious stone bath with thoughtful natural finishes." },
                terrace: { title: "Private Verandah", desc: "Outdoor seating overlooking tranquil gardens." }
            };

            this.activeZone = "chamber";
            this.angle = 0.45;
            this.targetAngle = 0.45;

            this.infoTitle = document.getElementById("zoneDetailTitle");
            this.infoFeatures = document.getElementById("zoneDetailFeatures");

            this.init();
        }

        init() {
            this.canvas.width = this.canvas.offsetWidth;
            this.canvas.height = this.canvas.offsetHeight;

            document.querySelectorAll("[data-3d-zone]").forEach(btn => {
                btn.addEventListener("click", () => {
                    this.selectZone(btn.getAttribute("data-3d-zone"));
                });
            });

            this.selectZone("chamber");
            this.render();
        }

        selectZone(key) {
            if (!this.zones[key]) return;
            this.activeZone = key;

            document.querySelectorAll("[data-3d-zone]").forEach(b => {
                b.classList.toggle("is-active", b.getAttribute("data-3d-zone") === key);
            });

            const z = this.zones[key];
            if (this.infoTitle) this.infoTitle.textContent = z.title;
            if (this.infoFeatures) this.infoFeatures.textContent = z.desc;

            if (key === "chamber") this.targetAngle = 0.45;
            if (key === "salon") this.targetAngle = -0.35;
            if (key === "bath") this.targetAngle = 1.15;
            if (key === "terrace") this.targetAngle = -0.95;
        }

        render() {
            this.angle += (this.targetAngle - this.angle) * 0.08;
            const ctx = this.ctx;
            const w = this.canvas.width;
            const h = this.canvas.height;
            ctx.clearRect(0, 0, w, h);

            const cx = w * 0.5;
            const cy = h * 0.58;
            const scale = Math.min(w, h) * 0.38;

            const project = (x, y, z) => {
                const rx = x * Math.cos(this.angle) - y * Math.sin(this.angle);
                const ry = x * Math.sin(this.angle) + y * Math.cos(this.angle);
                return { x: cx + rx * scale, y: cy + ry * scale * 0.32 - z * scale * 0.75 };
            };

            // Draw illustrative layout slab
            ctx.beginPath();
            const p1 = project(-1.2, -0.9, 0);
            const p2 = project(1.2, -0.9, 0);
            const p3 = project(1.2, 0.9, 0);
            const p4 = project(-1.2, 0.9, 0);
            ctx.moveTo(p1.x, p1.y); ctx.lineTo(p2.x, p2.y); ctx.lineTo(p3.x, p3.y); ctx.lineTo(p4.x, p4.y);
            ctx.closePath();
            ctx.fillStyle = "#1E1815";
            ctx.fill();
            ctx.strokeStyle = "rgba(198, 150, 84, 0.3)";
            ctx.stroke();

            const drawZone = (x1, y1, x2, y2, height, zoneKey) => {
                const isActive = this.activeZone === zoneKey;
                const bp1 = project(x1, y1, 0);
                const bp2 = project(x2, y1, 0);
                const bp3 = project(x2, y2, 0);
                const bp4 = project(x1, y2, 0);

                ctx.beginPath();
                ctx.moveTo(bp1.x, bp1.y); ctx.lineTo(bp2.x, bp2.y); ctx.lineTo(bp3.x, bp3.y); ctx.lineTo(bp4.x, bp4.y);
                ctx.closePath();
                ctx.fillStyle = isActive ? "rgba(198, 150, 84, 0.4)" : "rgba(255, 255, 255, 0.05)";
                ctx.fill();
                ctx.strokeStyle = isActive ? "#CDA05D" : "rgba(198, 150, 84, 0.2)";
                ctx.stroke();
            };

            drawZone(-1.1, -0.8, 0.1, -0.05, 0.45, "chamber");
            drawZone(-1.1, 0.05, 0.1, 0.8, 0.4, "salon");
            drawZone(0.2, -0.8, 1.1, -0.05, 0.35, "bath");
            drawZone(0.2, 0.05, 1.1, 0.8, 0.2, "terrace");

            requestAnimationFrame(() => this.render());
        }
    }

    const stage3d = document.querySelector("[data-3d-explorer]");
    if (stage3d) new PalaceSpatialExplorer(stage3d);

    // ==========================================================================
    // 5. PHOTOGRAPHY LIGHTBOX
    // ==========================================================================
    const lightbox = document.getElementById("palaceLightbox");
    const lightboxImg = document.getElementById("palaceLightboxImg");
    const lightboxCaption = document.getElementById("palaceLightboxCaption");
    const lightboxClose = document.getElementById("palaceLightboxClose");
    const lightboxPrev = document.getElementById("palaceLightboxPrev");
    const lightboxNext = document.getElementById("palaceLightboxNext");

    let galleryItems = [];
    let currentGalleryIdx = 0;

    const openLightbox = (idx) => {
        if (!lightbox || !galleryItems[idx]) return;
        currentGalleryIdx = idx;
        const item = galleryItems[idx];
        lightboxImg.src = item.src;
        lightboxImg.alt = item.alt || "Sharann";
        lightboxCaption.textContent = item.caption || item.alt || "";
        lightbox.showModal();
        document.body.style.overflow = "hidden";
    };

    const closeLightbox = () => {
        if (!lightbox) return;
        lightbox.close();
        document.body.style.overflow = "";
    };

    if (lightbox) {
        galleryItems = Array.from(document.querySelectorAll("[data-gallery-item]")).map((el, i) => {
            const img = el.querySelector("img");
            const caption = el.querySelector(".sp-gallery-item__caption")?.textContent || img?.alt;
            el.addEventListener("click", () => openLightbox(i));
            return { src: img?.src, alt: img?.alt, caption };
        });

        if (lightboxClose) lightboxClose.addEventListener("click", closeLightbox);
        lightbox.addEventListener("click", (e) => {
            if (e.target === lightbox) closeLightbox();
        });

        if (lightboxPrev) {
            lightboxPrev.addEventListener("click", () => {
                currentGalleryIdx = (currentGalleryIdx - 1 + galleryItems.length) % galleryItems.length;
                openLightbox(currentGalleryIdx);
            });
        }

        if (lightboxNext) {
            lightboxNext.addEventListener("click", () => {
                currentGalleryIdx = (currentGalleryIdx + 1) % galleryItems.length;
                openLightbox(currentGalleryIdx);
            });
        }

        document.addEventListener("keydown", (e) => {
            if (!lightbox.open) return;
            if (e.key === "ArrowLeft") lightboxPrev?.click();
            if (e.key === "ArrowRight") lightboxNext?.click();
        });
    }

    // Gallery Category Filtering
    const filterButtons = document.querySelectorAll("[data-gallery-filter]");
    if (filterButtons.length > 0) {
        filterButtons.forEach(btn => {
            btn.addEventListener("click", () => {
                const category = btn.getAttribute("data-gallery-filter");
                filterButtons.forEach(b => b.classList.toggle("is-active", b === btn));

                document.querySelectorAll("[data-gallery-item]").forEach(item => {
                    const itemCat = item.getAttribute("data-category") || "all";
                    if (category === "all" || itemCat === category) {
                        item.style.display = "";
                    } else {
                        item.style.display = "none";
                    }
                });
            });
        });
    }

    // ==========================================================================
    // 6. SCROLL REVEALS
    // ==========================================================================
    if (!reducedMotion) {
        const revealObserver = new IntersectionObserver((entries) => {
            entries.forEach(entry => {
                if (entry.isIntersecting) {
                    entry.target.classList.add("is-visible");
                    revealObserver.unobserve(entry.target);
                }
            });
        }, { threshold: 0.15 });

        document.querySelectorAll(".sp-reveal").forEach(el => revealObserver.observe(el));
    } else {
        document.querySelectorAll(".sp-reveal").forEach(el => el.classList.add("is-visible"));
    }
})();
