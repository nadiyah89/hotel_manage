/**
 * SHARANNOS LUXURY F&B MENU MANAGEMENT — WORKSPACE SCRIPT
 * Manages 3-panel workspace, slide-out dish editor drawer, quick actions,
 * modifier groups, category reordering, and modal forms.
 */

(function () {
    'use strict';

    let isFormDirty = false;
    let currentEditingDishId = 0;

    // Wait for DOM
    document.addEventListener('DOMContentLoaded', function () {
        initDrawerEvents();
        initQuickToggles();
        initCategoryReordering();
        initModifierEditor();
        initImageUploadPreview();
        initVenueAndScheduleModals();
        initSearchAndFilters();
    });

    // ========================================================
    // 1. DISH DRAWER MANAGEMENT
    // ========================================================
    function initDrawerEvents() {
        const drawer = document.getElementById('shDishDrawer');
        const backdrop = document.getElementById('shDishDrawerBackdrop');
        const closeBtn = document.getElementById('shDrawerCloseBtn');
        const cancelBtn = document.getElementById('shDrawerCancelBtn');
        const dishForm = document.getElementById('shDishForm');

        if (!drawer) return;

        // Open drawer for new dish
        document.querySelectorAll('.btn-add-dish').forEach(btn => {
            btn.addEventListener('click', function (e) {
                e.preventDefault();
                const venueId = this.getAttribute('data-venue-id');
                const menuId = this.getAttribute('data-menu-id');
                const categoryId = this.getAttribute('data-category-id');
                openDishDrawer(0, venueId, menuId, categoryId);
            });
        });

        // Open drawer for existing dish
        document.querySelectorAll('.btn-edit-dish').forEach(btn => {
            btn.addEventListener('click', function (e) {
                e.preventDefault();
                const dishId = this.getAttribute('data-dish-id');
                openDishDrawer(dishId);
            });
        });

        // Close handlers
        if (closeBtn) closeBtn.addEventListener('click', attemptCloseDrawer);
        if (cancelBtn) cancelBtn.addEventListener('click', attemptCloseDrawer);
        if (backdrop) backdrop.addEventListener('click', attemptCloseDrawer);

        // ESC key handler
        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape') {
                if (drawer.classList.contains('open')) {
                    attemptCloseDrawer();
                }
            }
        });

        // Drawer Tabs
        document.querySelectorAll('.sh-drawer-tab-btn').forEach(tab => {
            tab.addEventListener('click', function () {
                document.querySelectorAll('.sh-drawer-tab-btn').forEach(t => t.classList.remove('active'));
                document.querySelectorAll('.sh-drawer-tab-content').forEach(c => c.classList.remove('active'));

                this.classList.add('active');
                const targetId = this.getAttribute('data-tab');
                const targetContent = document.getElementById(targetId);
                if (targetContent) targetContent.classList.add('active');
            });
        });

        // Mark form dirty on input
        if (dishForm) {
            dishForm.addEventListener('input', () => { isFormDirty = true; });
            dishForm.addEventListener('change', () => { isFormDirty = true; });

            dishForm.addEventListener('submit', function (e) {
                e.preventDefault();
                saveDishForm(this);
            });
        }
    }

    function openDishDrawer(dishId, venueId, menuId, categoryId) {
        currentEditingDishId = parseInt(dishId || '0', 10);
        isFormDirty = false;

        const drawer = document.getElementById('shDishDrawer');
        const backdrop = document.getElementById('shDishDrawerBackdrop');
        const titleEl = document.getElementById('shDrawerTitle');
        const form = document.getElementById('shDishForm');

        if (!drawer || !form) return;

        // Reset tab to first tab (Basics)
        const firstTab = document.querySelector('.sh-drawer-tab-btn');
        if (firstTab) firstTab.click();

        // Clear existing modifiers container
        const modContainer = document.getElementById('shModifierGroupsContainer');
        if (modContainer) modContainer.innerHTML = '';

        if (currentEditingDishId > 0) {
            if (titleEl) titleEl.innerHTML = '<i class="fa fa-cutlery"></i> Edit Dish';

            // Fetch details via AJAX
            fetch(`/FoodMenu/GetDishDetails?id=${currentEditingDishId}`)
                .then(r => r.json())
                .then(data => {
                    populateDishForm(data);
                    drawer.classList.add('open');
                    if (backdrop) backdrop.classList.add('open');
                })
                .catch(err => {
                    if (window.toastr) toastr.error('Failed loading dish details.');
                    console.error(err);
                });
        } else {
            if (titleEl) titleEl.innerHTML = '<i class="fa fa-plus-circle"></i> Add New Dish';
            form.reset();

            // Set preset IDs
            document.getElementById('dishId').value = '0';
            if (venueId) document.getElementById('dishVenueId').value = venueId;
            if (menuId) document.getElementById('dishMenuId').value = menuId;
            if (categoryId) document.getElementById('dishCategoryId').value = categoryId;
            const cuisineSelect = document.getElementById('dishCuisine');
            if (cuisineSelect && !cuisineSelect.value) cuisineSelect.value = 'North Indian';

            // Defaults
            document.getElementById('dishPrepMinutes').value = '20';
            document.getElementById('dishKitchenStation').value = 'Main Kitchen';
            setClassificationRadio(1); // Vegetarian default
            updateCheckboxStyles();

            // Reset image preview and hero badges
            const heroImg = document.getElementById('dishHeroImagePreview');
            if (heroImg) heroImg.src = '/uploads/brand/dish-placeholder.svg';
            const pathInput = document.getElementById('dishImagePath');
            if (pathInput) pathInput.value = '';
            const removeInput = document.getElementById('dishRemoveImage');
            if (removeInput) removeInput.value = 'false';
            const fileInput = document.getElementById('dishImageFileInput');
            if (fileInput) fileInput.value = '';

            const codeBadge = document.getElementById('dishDrawerCodeBadge');
            if (codeBadge) codeBadge.textContent = '#NEW';
            const stationBadge = document.getElementById('dishDrawerStationBadge');
            if (stationBadge) stationBadge.textContent = 'Main Kitchen';

            syncLivePreview();

            drawer.classList.add('open');
            if (backdrop) backdrop.classList.add('open');
        }
    }

    function attemptCloseDrawer() {
        if (isFormDirty) {
            if (!confirm('You have unsaved changes in the Dish Editor. Are you sure you want to discard them?')) {
                return;
            }
        }
        forceCloseDrawer();
    }

    function forceCloseDrawer() {
        const drawer = document.getElementById('shDishDrawer');
        const backdrop = document.getElementById('shDishDrawerBackdrop');
        if (drawer) drawer.classList.remove('open');
        if (backdrop) backdrop.classList.remove('open');
        isFormDirty = false;
    }

    function populateDishForm(data) {
        document.getElementById('dishId').value = data.id;
        document.getElementById('dishVenueId').value = data.venueId || '';
        document.getElementById('dishMenuId').value = data.menuId || '';
        document.getElementById('dishCategoryId').value = data.categoryId || '';
        const cuisineSelect = document.getElementById('dishCuisine');
        if (cuisineSelect) cuisineSelect.value = data.cuisine || 'North Indian';
        document.getElementById('dishName').value = data.name || '';
        document.getElementById('dishDescription').value = data.description || '';
        document.getElementById('dishPrice').value = data.price || 0;
        document.getElementById('dishServingSize').value = data.servingSize || '';
        document.getElementById('dishPrepMinutes').value = data.prepMinutes || 20;
        document.getElementById('dishKitchenStation').value = data.kitchenStation || 'Main Kitchen';

        // Hero Image preview & badges
        const heroImg = document.getElementById('dishHeroImagePreview');
        const imgSrc = (data.imagePath && data.imagePath.trim() !== '') ? data.imagePath : '/uploads/brand/dish-placeholder.svg';
        if (heroImg) heroImg.src = imgSrc;

        const pathInput = document.getElementById('dishImagePath');
        if (pathInput) pathInput.value = data.imagePath || '';
        const removeInput = document.getElementById('dishRemoveImage');
        if (removeInput) removeInput.value = 'false';
        const fileInput = document.getElementById('dishImageFileInput');
        if (fileInput) fileInput.value = '';

        const codeBadge = document.getElementById('dishDrawerCodeBadge');
        if (codeBadge) codeBadge.textContent = '#' + String(data.id).padStart(3, '0');
        const stationBadge = document.getElementById('dishDrawerStationBadge');
        if (stationBadge) stationBadge.textContent = data.kitchenStation || 'Main Kitchen';

        // Classification
        setClassificationRadio(data.baseFoodType);

        // Dietary Flags bitmask
        const dietaryVal = data.dietaryFlags || 0;
        document.querySelectorAll('input[name="DietaryFlagsCheck"]').forEach(cb => {
            const flagVal = parseInt(cb.value, 10);
            cb.checked = (dietaryVal & flagVal) === flagVal;
        });

        // Allergen Flags bitmask
        const allergenVal = data.allergenFlags || 0;
        document.querySelectorAll('input[name="AllergenFlagsCheck"]').forEach(cb => {
            const flagVal = parseInt(cb.value, 10);
            cb.checked = (allergenVal & flagVal) === flagVal;
        });

        // Spice Level
        const spiceSelect = document.getElementById('dishSpiceLevel');
        if (spiceSelect) spiceSelect.value = data.spiceLevel || 0;

        // Channels & Status
        document.getElementById('dishIsAvailable').checked = !!data.isAvailable;
        document.getElementById('dishIsSoldOut').checked = !!data.isSoldOut;
        document.getElementById('dishIsFeatured').checked = !!data.isFeatured;
        document.getElementById('dishIsArchived').checked = !!data.isArchived;

        document.getElementById('dishIsRoomService').checked = !!data.isRoomServiceEligible;
        document.getElementById('dishIsDineIn').checked = !!data.isDineInEligible;
        document.getElementById('dishIsTakeaway').checked = !!data.isTakeawayEligible;
        document.getElementById('dishIsBanquet').checked = !!data.isBanquetEligible;

        updateCheckboxStyles();

        // Modifiers
        const modContainer = document.getElementById('shModifierGroupsContainer');
        if (modContainer) {
            modContainer.innerHTML = '';
            if (data.modifierGroups && data.modifierGroups.length > 0) {
                data.modifierGroups.forEach(g => renderModifierGroup(g));
            }
        }

        isFormDirty = false;
    }

    function setClassificationRadio(typeVal) {
        document.querySelectorAll('input[name="BaseFoodType"]').forEach(r => {
            const label = r.closest('.sh-class-card-label');
            if (parseInt(r.value, 10) === parseInt(typeVal, 10)) {
                r.checked = true;
                if (label) label.classList.add('selected');
            } else {
                r.checked = false;
                if (label) label.classList.remove('selected');
            }
        });
    }

    function updateCheckboxStyles() {
        document.querySelectorAll('.sh-custom-checkbox-label input[type="checkbox"]').forEach(cb => {
            const label = cb.closest('.sh-custom-checkbox-label');
            if (label) {
                if (cb.checked) label.classList.add('checked');
                else label.classList.remove('checked');
            }
        });
    }

    // Save Dish Form
    function saveDishForm(form) {
        const formData = new FormData(form);

        // Compute DietaryFlags bitmask
        let dietarySum = 0;
        document.querySelectorAll('input[name="DietaryFlagsCheck"]:checked').forEach(cb => {
            dietarySum += parseInt(cb.value, 10);
        });
        formData.set('DietaryFlags', dietarySum);

        // Compute AllergenFlags bitmask
        let allergenSum = 0;
        document.querySelectorAll('input[name="AllergenFlagsCheck"]:checked').forEach(cb => {
            allergenSum += parseInt(cb.value, 10);
        });
        formData.set('AllergenFlags', allergenSum);

        // Serialize Modifier Groups to JSON
        const modifierGroups = collectModifierGroups();
        formData.set('ModifierGroupsJson', JSON.stringify(modifierGroups));

        const token = form.querySelector('input[name="__RequestVerificationToken"]')?.value
            || document.querySelector('input[name="__RequestVerificationToken"]')?.value
            || '';
        if (token && !formData.has('__RequestVerificationToken')) {
            formData.set('__RequestVerificationToken', token);
        }

        const submitBtn = form.querySelector('button[type="submit"]');
        if (submitBtn) submitBtn.disabled = true;

        fetch('/FoodMenu/SaveDish', {
            method: 'POST',
            headers: {
                'RequestVerificationToken': token
            },
            body: formData
        })
        .then(r => r.text().then(text => {
            const payload = text ? JSON.parse(text) : {};
            if (!r.ok && !payload.error) {
                payload.error = `Save failed with HTTP ${r.status}.`;
            }
            return payload;
        }))
        .then(res => {
            if (submitBtn) submitBtn.disabled = false;
            if (res.success) {
                if (window.toastr) toastr.success(res.message || 'Dish saved successfully.');
                forceCloseDrawer();
                setTimeout(() => window.location.reload(), 600);
            } else {
                if (window.toastr) toastr.error(res.error || 'Failed saving dish.');
            }
        })
        .catch(err => {
            if (submitBtn) submitBtn.disabled = false;
            if (window.toastr) toastr.error('An unexpected error occurred while saving.');
            console.error(err);
        });
    }

    // ========================================================
    // 2. QUICK TOGGLES (86'D, AVAILABLE, ARCHIVE, PRICE)
    // ========================================================
    function initQuickToggles() {
        const tokenInput = document.querySelector('input[name="__RequestVerificationToken"]');
        const token = tokenInput ? tokenInput.value : '';

        // Quick 86 / Sold-Out
        document.querySelectorAll('.btn-toggle-86').forEach(btn => {
            btn.addEventListener('click', function (e) {
                e.preventDefault();
                const dishId = this.getAttribute('data-dish-id');

                fetch('/FoodMenu/ToggleSoldOut', {
                    method: 'POST',
                    headers: {
                        'Content-Type': 'application/x-www-form-urlencoded',
                        'RequestVerificationToken': token
                    },
                    body: `id=${dishId}`
                })
                .then(r => r.json())
                .then(res => {
                    if (res.success) {
                        if (window.toastr) toastr.info(res.message);
                        setTimeout(() => window.location.reload(), 500);
                    } else {
                        if (window.toastr) toastr.error(res.error || 'Permission denied or error.');
                    }
                })
                .catch(err => console.error(err));
            });
        });

        // Quick Archive / Restore
        document.querySelectorAll('.btn-toggle-archive').forEach(btn => {
            btn.addEventListener('click', function (e) {
                e.preventDefault();
                const dishId = this.getAttribute('data-dish-id');

                fetch('/FoodMenu/ToggleArchived', {
                    method: 'POST',
                    headers: {
                        'Content-Type': 'application/x-www-form-urlencoded',
                        'RequestVerificationToken': token
                    },
                    body: `id=${dishId}`
                })
                .then(r => r.json())
                .then(res => {
                    if (res.success) {
                        if (window.toastr) toastr.success(res.message);
                        setTimeout(() => window.location.reload(), 500);
                    } else {
                        if (window.toastr) toastr.error(res.error || 'Failed updating archival state.');
                    }
                });
            });
        });

        // Quick Price Update
        document.querySelectorAll('.btn-quick-price').forEach(btn => {
            btn.addEventListener('click', function (e) {
                e.preventDefault();
                const dishId = this.getAttribute('data-dish-id');
                const currentPrice = this.getAttribute('data-current-price');

                const newPriceStr = prompt('Enter updated price (₹):', currentPrice);
                if (newPriceStr === null) return; // cancelled

                const newPrice = parseFloat(newPriceStr);
                if (isNaN(newPrice) || newPrice < 0) {
                    if (window.toastr) toastr.warning('Please enter a valid non-negative price.');
                    return;
                }

                fetch('/FoodMenu/QuickUpdatePrice', {
                    method: 'POST',
                    headers: {
                        'Content-Type': 'application/x-www-form-urlencoded',
                        'RequestVerificationToken': token
                    },
                    body: `id=${dishId}&newPrice=${newPrice}`
                })
                .then(r => r.json())
                .then(res => {
                    if (res.success) {
                        if (window.toastr) toastr.success(res.message);
                        setTimeout(() => window.location.reload(), 500);
                    } else {
                        if (window.toastr) toastr.error(res.error || 'Permission denied or error.');
                    }
                });
            });
        });
    }

    // ========================================================
    // 3. CATEGORY REORDERING
    // ========================================================
    function initCategoryReordering() {
        const tokenInput = document.querySelector('input[name="__RequestVerificationToken"]');
        const token = tokenInput ? tokenInput.value : '';

        document.querySelectorAll('.btn-reorder-category').forEach(btn => {
            btn.addEventListener('click', function (e) {
                e.preventDefault();
                const menuId = parseInt(this.getAttribute('data-menu-id'), 10);
                const categoryId = parseInt(this.getAttribute('data-category-id'), 10);
                const direction = this.getAttribute('data-direction'); // "up" or "down"

                const categoryElements = Array.from(document.querySelectorAll(`.sh-category-section[data-menu-id="${menuId}"]`));
                const currentIdx = categoryElements.findIndex(el => parseInt(el.getAttribute('data-category-id'), 10) === categoryId);

                if (currentIdx === -1) return;

                const targetIdx = direction === 'up' ? currentIdx - 1 : currentIdx + 1;
                if (targetIdx < 0 || targetIdx >= categoryElements.length) return;

                // Swap
                const ids = categoryElements.map(el => parseInt(el.getAttribute('data-category-id'), 10));
                const temp = ids[currentIdx];
                ids[currentIdx] = ids[targetIdx];
                ids[targetIdx] = temp;

                fetch(`/FoodMenu/ReorderCategories?menuId=${menuId}`, {
                    method: 'POST',
                    headers: {
                        'Content-Type': 'application/json',
                        'RequestVerificationToken': token
                    },
                    body: JSON.stringify(ids)
                })
                .then(r => r.json())
                .then(res => {
                    if (res.success) {
                        if (window.toastr) toastr.success('Category order updated.');
                        setTimeout(() => window.location.reload(), 400);
                    } else {
                        if (window.toastr) toastr.error(res.error || 'Failed reordering categories.');
                    }
                });
            });
        });
    }

    // ========================================================
    // 4. MODIFIER GROUPS & OPTIONS DYNAMIC EDITOR
    // ========================================================
    function initModifierEditor() {
        const addGroupBtn = document.getElementById('shAddModifierGroupBtn');
        if (addGroupBtn) {
            addGroupBtn.addEventListener('click', function (e) {
                e.preventDefault();
                renderModifierGroup({
                    id: 0,
                    title: 'New Modifier (e.g. Bread Choice)',
                    minSelections: 0,
                    maxSelections: 1,
                    isRequired: false,
                    sortOrder: 1,
                    options: [
                        { id: 0, name: 'Standard / Included', priceDelta: 0, isDefault: true, isAvailable: true }
                    ]
                });
                isFormDirty = true;
            });
        }
    }

    function renderModifierGroup(group) {
        const container = document.getElementById('shModifierGroupsContainer');
        if (!container) return;

        const groupDiv = document.createElement('div');
        groupDiv.className = 'sh-modifier-group-card';
        groupDiv.setAttribute('data-group-id', group.id || 0);

        groupDiv.innerHTML = `
            <div class="sh-mod-group-header">
                <div style="flex:1;margin-right:10px;">
                    <input type="text" class="sh-form-control mod-group-title" value="${escapeHtml(group.title || '')}" placeholder="Modifier Group Title (e.g. Cooking Style)" />
                </div>
                <div style="display:flex;align-items:center;gap:6px;">
                    <button type="button" class="sh-btn-ghost btn-remove-mod-group" style="color:#DC2626;padding:4px 8px;font-size:0.75rem;" title="Delete Group">
                        <i class="fa fa-trash"></i>
                    </button>
                </div>
            </div>
            <div style="display:grid;grid-template-columns:1fr 1fr auto;gap:10px;margin-bottom:10px;font-size:0.78rem;">
                <div>
                    <label style="color:var(--sh-text-muted);">Min Selections:</label>
                    <input type="number" class="sh-form-control mod-group-min" min="0" max="10" value="${group.minSelections ?? 0}" style="padding:4px 8px;font-size:0.8rem;" />
                </div>
                <div>
                    <label style="color:var(--sh-text-muted);">Max Selections:</label>
                    <input type="number" class="sh-form-control mod-group-max" min="1" max="10" value="${group.maxSelections ?? 1}" style="padding:4px 8px;font-size:0.8rem;" />
                </div>
                <div style="display:flex;align-items:flex-end;padding-bottom:6px;">
                    <label style="display:flex;align-items:center;gap:4px;cursor:pointer;">
                        <input type="checkbox" class="mod-group-required" ${group.isRequired ? 'checked' : ''} />
                        <span>Required</span>
                    </label>
                </div>
            </div>
            <div class="sh-mod-options-list"></div>
            <button type="button" class="sh-btn-ghost btn-add-mod-option" style="font-size:0.75rem;padding:4px 10px;">
                <i class="fa fa-plus"></i> Add Option
            </button>
        `;

        const optionsList = groupDiv.querySelector('.sh-mod-options-list');
        if (group.options && group.options.length > 0) {
            group.options.forEach(opt => renderModifierOption(optionsList, opt));
        }

        // Add option click
        groupDiv.querySelector('.btn-add-mod-option').addEventListener('click', function () {
            renderModifierOption(optionsList, { id: 0, name: '', priceDelta: 0, isDefault: false, isAvailable: true });
            isFormDirty = true;
        });

        // Remove group click
        groupDiv.querySelector('.btn-remove-mod-group').addEventListener('click', function () {
            if (confirm('Delete this modifier group?')) {
                groupDiv.remove();
                isFormDirty = true;
            }
        });

        container.appendChild(groupDiv);
    }

    function renderModifierOption(listEl, opt) {
        const row = document.createElement('div');
        row.className = 'sh-mod-option-row';
        row.setAttribute('data-option-id', opt.id || 0);

        row.innerHTML = `
            <input type="text" class="sh-form-control mod-opt-name" value="${escapeHtml(opt.name || '')}" placeholder="Option name (e.g. Masala Fried, Large)" style="padding:5px 8px;font-size:0.8rem;" />
            <input type="number" step="0.01" class="sh-form-control mod-opt-delta" value="${opt.priceDelta ?? 0}" placeholder="+₹ Delta" style="padding:5px 8px;font-size:0.8rem;" />
            <button type="button" class="sh-btn-ghost btn-remove-mod-opt" style="color:#DC2626;padding:4px;font-size:0.75rem;" title="Remove option">
                <i class="fa fa-times"></i>
            </button>
        `;

        row.querySelector('.btn-remove-mod-opt').addEventListener('click', function () {
            row.remove();
            isFormDirty = true;
        });

        listEl.appendChild(row);
    }

    function collectModifierGroups() {
        const groups = [];
        document.querySelectorAll('.sh-modifier-group-card').forEach((gEl, gIdx) => {
            const groupId = parseInt(gEl.getAttribute('data-group-id') || '0', 10);
            const title = gEl.querySelector('.mod-group-title')?.value || '';
            const minSel = parseInt(gEl.querySelector('.mod-group-min')?.value || '0', 10);
            const maxSel = parseInt(gEl.querySelector('.mod-group-max')?.value || '1', 10);
            const isReq = !!gEl.querySelector('.mod-group-required')?.checked;

            const options = [];
            gEl.querySelectorAll('.sh-mod-option-row').forEach((oEl, oIdx) => {
                const optId = parseInt(oEl.getAttribute('data-option-id') || '0', 10);
                const optName = oEl.querySelector('.mod-opt-name')?.value || '';
                const priceDelta = parseFloat(oEl.querySelector('.mod-opt-delta')?.value || '0');

                if (optName.trim() !== '') {
                    options.push({
                        id: optId,
                        name: optName.trim(),
                        priceDelta: isNaN(priceDelta) ? 0 : priceDelta,
                        isDefault: oIdx === 0,
                        isAvailable: true,
                        sortOrder: oIdx + 1
                    });
                }
            });

            if (title.trim() !== '') {
                groups.push({
                    id: groupId,
                    title: title.trim(),
                    minSelections: minSel,
                    maxSelections: Math.max(minSel, maxSel),
                    isRequired: isReq,
                    sortOrder: gIdx + 1,
                    options: options
                });
            }
        });
        return groups;
    }

    // ========================================================
    // 5. IMAGE PREVIEW & LIVE WORKSPACE SYNC
    // ========================================================
    function initImageUploadPreview() {
        const dishFileInput = document.getElementById('dishImageFileInput');
        const dishHeroPreview = document.getElementById('dishHeroImagePreview');
        const btnChangeDish = document.getElementById('btnChangeDishPhoto');
        const btnRemoveDish = document.getElementById('btnRemoveDishPhoto');
        const dishPathInput = document.getElementById('dishImagePath');
        const dishRemoveInput = document.getElementById('dishRemoveImage');

        if (btnChangeDish && dishFileInput) {
            btnChangeDish.addEventListener('click', function () {
                dishFileInput.click();
            });
        }

        if (dishFileInput) {
            dishFileInput.addEventListener('change', function () {
                if (this.files && this.files[0]) {
                    const reader = new FileReader();
                    reader.onload = function (e) {
                        if (dishHeroPreview) dishHeroPreview.src = e.target.result;
                        const previewCardImg = document.getElementById('previewDishImg');
                        if (previewCardImg) previewCardImg.src = e.target.result;
                    };
                    reader.readAsDataURL(this.files[0]);
                    if (dishRemoveInput) dishRemoveInput.value = 'false';
                    isFormDirty = true;
                }
            });
        }

        if (btnRemoveDish) {
            btnRemoveDish.addEventListener('click', function () {
                if (dishHeroPreview) dishHeroPreview.src = '/uploads/brand/dish-placeholder.svg';
                const previewCardImg = document.getElementById('previewDishImg');
                if (previewCardImg) previewCardImg.src = '/uploads/brand/dish-placeholder.svg';
                if (dishPathInput) dishPathInput.value = '';
                if (dishRemoveInput) dishRemoveInput.value = 'true';
                if (dishFileInput) dishFileInput.value = '';
                isFormDirty = true;
            });
        }

        // Venue photo buttons
        const venueFileInput = document.getElementById('venueModalImageFileInput');
        const venuePreview = document.getElementById('venueModalImagePreview');
        const btnChangeVenue = document.getElementById('btnChangeVenuePhoto');
        const btnRemoveVenue = document.getElementById('btnRemoveVenuePhoto');
        const venuePathInput = document.getElementById('venueModalImagePath');
        const venueRemoveInput = document.getElementById('venueModalRemoveImage');

        if (btnChangeVenue && venueFileInput) {
            btnChangeVenue.addEventListener('click', function () {
                venueFileInput.click();
            });
        }

        if (venueFileInput) {
            venueFileInput.addEventListener('change', function () {
                if (this.files && this.files[0]) {
                    const reader = new FileReader();
                    reader.onload = function (e) {
                        if (venuePreview) venuePreview.src = e.target.result;
                    };
                    reader.readAsDataURL(this.files[0]);
                    if (venueRemoveInput) venueRemoveInput.value = 'false';
                }
            });
        }

        if (btnRemoveVenue) {
            btnRemoveVenue.addEventListener('click', function () {
                if (venuePreview) venuePreview.src = '/uploads/brand/venue-placeholder.svg';
                if (venuePathInput) venuePathInput.value = '';
                if (venueRemoveInput) venueRemoveInput.value = 'true';
                if (venueFileInput) venueFileInput.value = '';
            });
        }

        // Input listeners for live preview synchronization
        ['dishName', 'dishPrice', 'dishServingSize', 'dishPrepMinutes', 'dishKitchenStation', 'dishDescription'].forEach(id => {
            const el = document.getElementById(id);
            if (el) {
                el.addEventListener('input', syncLivePreview);
                el.addEventListener('change', syncLivePreview);
            }
        });
        document.querySelectorAll('input[name="BaseFoodType"]').forEach(r => {
            r.addEventListener('change', syncLivePreview);
        });
        ['dishIsSoldOut', 'dishIsArchived', 'dishIsAvailable'].forEach(id => {
            const el = document.getElementById(id);
            if (el) el.addEventListener('change', syncLivePreview);
        });
    }

    function syncLivePreview() {
        const name = document.getElementById('dishName')?.value || 'Dish Name';
        const price = parseFloat(document.getElementById('dishPrice')?.value || '0');
        const desc = document.getElementById('dishDescription')?.value || 'Artisanal culinary preparation with palace spices.';
        const prep = document.getElementById('dishPrepMinutes')?.value || '20';
        const station = document.getElementById('dishKitchenStation')?.value || 'Main Kitchen';
        const portion = document.getElementById('dishServingSize')?.value || 'Serves 2';
        const heroImg = document.getElementById('dishHeroImagePreview')?.src || '/uploads/brand/dish-placeholder.svg';

        const nameEl = document.getElementById('previewDishName');
        const priceEl = document.getElementById('previewDishPrice');
        const descEl = document.getElementById('previewDishDesc');
        const prepEl = document.getElementById('previewDishPrep');
        const stationEl = document.getElementById('previewDishStation');
        const portionEl = document.getElementById('previewDishPortionBadge');
        const imgEl = document.getElementById('previewDishImg');
        const indEl = document.getElementById('previewDishTypeIndicator');
        const statusEl = document.getElementById('previewDishStatus');

        if (nameEl) nameEl.textContent = name;
        if (priceEl) priceEl.innerHTML = '&#8377;' + (isNaN(price) ? '0.00' : price.toFixed(2));
        if (descEl) descEl.textContent = desc;
        if (prepEl) prepEl.textContent = prep;
        if (stationEl) stationEl.textContent = station;
        if (portionEl) portionEl.textContent = portion || 'Standard';
        if (imgEl) imgEl.src = heroImg;

        const selType = document.querySelector('input[name="BaseFoodType"]:checked')?.value || '1';
        if (indEl) {
            indEl.className = 'sh-food-indicator ' + (selType === '1' ? 'veg' : (selType === '2' ? 'nonveg' : 'egg'));
        }

        const isSoldOut = document.getElementById('dishIsSoldOut')?.checked;
        const isArchived = document.getElementById('dishIsArchived')?.checked;
        const isAvailable = document.getElementById('dishIsAvailable')?.checked;

        if (statusEl) {
            if (isArchived) {
                statusEl.className = 'sh-status-pill archived';
                statusEl.textContent = 'Archived';
            } else if (isSoldOut) {
                statusEl.className = 'sh-status-pill soldout';
                statusEl.textContent = "86'd / Sold Out";
            } else if (isAvailable) {
                statusEl.className = 'sh-status-pill available';
                statusEl.textContent = 'Available';
            } else {
                statusEl.className = 'sh-status-pill pending';
                statusEl.textContent = 'Unpublished';
            }
        }
    }

    // ========================================================
    // 6. VENUE, MENU, CATEGORY, SCHEDULE MODALS
    // ========================================================
    function initVenueAndScheduleModals() {
        const tokenInput = document.querySelector('input[name="__RequestVerificationToken"]');
        const token = tokenInput ? tokenInput.value : '';

        // Classification radio card selection styling
        document.querySelectorAll('.sh-class-card-label input[type="radio"]').forEach(r => {
            r.addEventListener('change', function () {
                document.querySelectorAll('.sh-class-card-label').forEach(l => l.classList.remove('selected'));
                if (this.checked) this.closest('.sh-class-card-label')?.classList.add('selected');
                isFormDirty = true;
            });
        });

        // Dietary and allergen checkboxes styling
        document.querySelectorAll('.sh-custom-checkbox-label input[type="checkbox"]').forEach(cb => {
            cb.addEventListener('change', function () {
                const label = this.closest('.sh-custom-checkbox-label');
                if (label) {
                    if (this.checked) label.classList.add('checked');
                    else label.classList.remove('checked');
                }
                isFormDirty = true;
            });
        });

        // Edit Venue buttons
        document.querySelectorAll('.btn-edit-venue').forEach(btn => {
            btn.addEventListener('click', function (e) {
                e.preventDefault();
                const venueId = this.getAttribute('data-venue-id');
                if (!venueId) return;

                fetch(`/FoodMenu/GetVenueDetails?id=${venueId}`)
                    .then(r => r.json())
                    .then(data => {
                        document.getElementById('venueModalId').value = data.id;
                        document.getElementById('venueModalName').value = data.name || '';
                        document.getElementById('venueModalCode').value = data.code || '';
                        document.getElementById('venueModalType').value = data.venueType || 1;
                        document.getElementById('venueModalCuisine').value = data.cuisine || '';
                        document.getElementById('venueModalHoursDisplay').value = data.openingHoursDisplay || '';
                        document.getElementById('venueModalDressCode').value = data.dressCode || '';
                        document.getElementById('venueModalExtension').value = data.extension || '';
                        document.getElementById('venueModalDesc').value = data.description || '';
                        document.getElementById('venueModalIsActive').checked = !!data.isActive;
                        document.getElementById('venueModalSort').value = data.sortOrder || 1;

                        const preview = document.getElementById('venueModalImagePreview');
                        const imgPath = data.imagePath && data.imagePath.trim() !== '' ? data.imagePath : '/uploads/brand/venue-placeholder.svg';
                        if (preview) preview.src = imgPath;
                        document.getElementById('venueModalImagePath').value = data.imagePath || '';
                        document.getElementById('venueModalRemoveImage').value = 'false';
                        document.getElementById('venueModalImageFileInput').value = '';

                        if (window.jQuery) {
                            $('#shVenueModal').modal('show');
                        }
                    })
                    .catch(err => console.error(err));
            });
        });

        // Add Venue buttons reset
        document.querySelectorAll('.btn-add-outlet-nav').forEach(btn => {
            btn.addEventListener('click', function () {
                document.getElementById('venueModalId').value = '0';
                document.getElementById('venueModalName').value = '';
                document.getElementById('venueModalCode').value = '';
                document.getElementById('venueModalType').value = '2';
                document.getElementById('venueModalCuisine').value = '';
                document.getElementById('venueModalHoursDisplay').value = '07:00 - 23:00';
                document.getElementById('venueModalDressCode').value = 'Smart Casual';
                document.getElementById('venueModalExtension').value = '';
                document.getElementById('venueModalDesc').value = '';
                document.getElementById('venueModalIsActive').checked = true;
                document.getElementById('venueModalSort').value = '1';

                const preview = document.getElementById('venueModalImagePreview');
                if (preview) preview.src = '/uploads/brand/venue-placeholder.svg';
                document.getElementById('venueModalImagePath').value = '';
                document.getElementById('venueModalRemoveImage').value = 'false';
                document.getElementById('venueModalImageFileInput').value = '';
            });
        });

        // Venue Save Form (Multipart FormData)
        const venueForm = document.getElementById('shVenueModalForm');
        if (venueForm) {
            venueForm.addEventListener('submit', function (e) {
                e.preventDefault();
                const formData = new FormData();
                formData.append('Id', document.getElementById('venueModalId').value || '0');
                formData.append('PropertyId', '1');
                formData.append('Name', document.getElementById('venueModalName').value.trim());
                formData.append('Code', document.getElementById('venueModalCode').value.trim().toUpperCase());
                formData.append('VenueType', document.getElementById('venueModalType').value);
                formData.append('Cuisine', document.getElementById('venueModalCuisine').value.trim());
                formData.append('Description', document.getElementById('venueModalDesc').value.trim());
                formData.append('OpeningHoursDisplay', document.getElementById('venueModalHoursDisplay').value.trim());
                formData.append('DressCode', document.getElementById('venueModalDressCode').value.trim());
                formData.append('Extension', document.getElementById('venueModalExtension').value.trim());
                formData.append('IsActive', document.getElementById('venueModalIsActive').checked);
                formData.append('SortOrder', document.getElementById('venueModalSort').value || '1');
                formData.append('ImagePath', document.getElementById('venueModalImagePath').value || '');
                formData.append('RemoveImage', document.getElementById('venueModalRemoveImage').value === 'true');

                const fileInput = document.getElementById('venueModalImageFileInput');
                if (fileInput && fileInput.files && fileInput.files[0]) {
                    formData.append('ImageFile', fileInput.files[0]);
                }

                const submitBtn = venueForm.querySelector('button[type="submit"]');
                if (submitBtn) submitBtn.disabled = true;

                fetch('/FoodMenu/SaveVenue', {
                    method: 'POST',
                    headers: { 'RequestVerificationToken': token },
                    body: formData
                })
                .then(r => r.json())
                .then(res => {
                    if (submitBtn) submitBtn.disabled = false;
                    if (res.success) {
                        if (window.toastr) toastr.success('Venue saved successfully.');
                        if (window.jQuery) $('#shVenueModal').modal('hide');
                        setTimeout(() => window.location.reload(), 400);
                    } else {
                        if (window.toastr) toastr.error(res.error || 'Failed saving venue.');
                    }
                })
                .catch(err => {
                    if (submitBtn) submitBtn.disabled = false;
                    console.error(err);
                });
            });
        }

        // Menu Save Form
        const menuForm = document.getElementById('shMenuModalForm');
        if (menuForm) {
            menuForm.addEventListener('submit', function (e) {
                e.preventDefault();
                const data = {
                    id: parseInt(document.getElementById('menuModalId').value || '0', 10),
                    venueId: parseInt(document.getElementById('menuModalVenueId').value, 10),
                    name: document.getElementById('menuModalName').value.trim(),
                    mealPeriod: document.getElementById('menuModalMealPeriod').value.trim(),
                    isActive: document.getElementById('menuModalIsActive').checked,
                    sortOrder: parseInt(document.getElementById('menuModalSort').value || '1', 10)
                };

                fetch('/FoodMenu/SaveMenu', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token },
                    body: JSON.stringify(data)
                })
                .then(r => r.json())
                .then(res => {
                    if (res.success) {
                        if (window.toastr) toastr.success('Menu saved successfully.');
                        setTimeout(() => window.location.reload(), 400);
                    } else {
                        if (window.toastr) toastr.error(res.error || 'Failed saving menu.');
                    }
                });
            });
        }

        // Category Save Form
        const catForm = document.getElementById('shCategoryModalForm');
        if (catForm) {
            catForm.addEventListener('submit', function (e) {
                e.preventDefault();
                const data = {
                    id: parseInt(document.getElementById('catModalId').value || '0', 10),
                    menuId: parseInt(document.getElementById('catModalMenuId').value, 10),
                    name: document.getElementById('catModalName').value.trim(),
                    description: document.getElementById('catModalDesc').value.trim(),
                    isActive: document.getElementById('catModalIsActive').checked,
                    sortOrder: parseInt(document.getElementById('catModalSort').value || '1', 10)
                };

                fetch('/FoodMenu/SaveCategory', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token },
                    body: JSON.stringify(data)
                })
                .then(r => r.json())
                .then(res => {
                    if (res.success) {
                        if (window.toastr) toastr.success('Category saved successfully.');
                        setTimeout(() => window.location.reload(), 400);
                    } else {
                        if (window.toastr) toastr.error(res.error || 'Failed saving category.');
                    }
                });
            });
        }

        // Schedule Save Form
        const scheduleForm = document.getElementById('shScheduleModalForm');
        if (scheduleForm) {
            scheduleForm.addEventListener('submit', function (e) {
                e.preventDefault();
                const dayVal = document.getElementById('schedModalDay').value;
                const data = {
                    id: parseInt(document.getElementById('schedModalId').value || '0', 10),
                    venueId: parseInt(document.getElementById('schedModalVenueId').value, 10),
                    dayOfWeek: dayVal === '' ? null : parseInt(dayVal, 10),
                    openingTime: document.getElementById('schedModalOpen').value + ':00',
                    closingTime: document.getElementById('schedModalClose').value + ':00',
                    lastOrderTime: document.getElementById('schedModalLastOrder').value + ':00',
                    is24Hours: document.getElementById('schedModal24H').checked,
                    isClosed: document.getElementById('schedModalClosed').checked,
                    temporaryClosureReason: document.getElementById('schedModalReason').value.trim()
                };

                fetch('/FoodMenu/SaveVenueSchedule', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token },
                    body: JSON.stringify(data)
                })
                .then(r => r.json())
                .then(res => {
                    if (res.success) {
                        if (window.toastr) toastr.success('Operating schedule saved.');
                        setTimeout(() => window.location.reload(), 400);
                    } else {
                        if (window.toastr) toastr.error(res.error || 'Failed saving schedule.');
                    }
                });
            });
        }
    }

    // ========================================================
    // 7. SEARCH & FILTERS
    // ========================================================
    function initSearchAndFilters() {
        const searchInput = document.getElementById('shWorkspaceSearch');
        if (searchInput) {
            let searchTimeout = null;
            searchInput.addEventListener('input', function () {
                clearTimeout(searchTimeout);
                searchTimeout = setTimeout(() => {
                    applyWorkspaceFilters();
                }, 350);
            });
        }

        document.querySelectorAll('.sh-workspace-filter').forEach(f => {
            f.addEventListener('change', () => applyWorkspaceFilters());
        });
    }

    function applyWorkspaceFilters() {
        const searchVal = document.getElementById('shWorkspaceSearch')?.value || '';
        const typeVal = document.getElementById('shFilterType')?.value || 'all';
        const dietaryVal = document.getElementById('shFilterDietary')?.value || 'all';
        const statusVal = document.getElementById('shFilterStatus')?.value || 'all';
        const mealPeriodVal = document.getElementById('shFilterMealPeriod')?.value || 'all';
        const cuisineVal = document.getElementById('shFilterCuisine')?.value || 'all';
        const courseVal = document.getElementById('shFilterCourse')?.value || 'all';

        const params = new URLSearchParams(window.location.search);
        if (searchVal.trim() !== '') params.set('search', searchVal.trim());
        else params.delete('search');

        if (typeVal !== 'all') params.set('type', typeVal);
        else params.delete('type');

        if (dietaryVal !== 'all') params.set('dietary', dietaryVal);
        else params.delete('dietary');

        if (statusVal !== 'all') params.set('status', statusVal);
        else params.delete('status');

        if (mealPeriodVal !== 'all') params.set('mealPeriod', mealPeriodVal);
        else params.delete('mealPeriod');

        if (cuisineVal !== 'all') params.set('cuisine', cuisineVal);
        else params.delete('cuisine');

        if (courseVal !== 'all') params.set('course', courseVal);
        else params.delete('course');

        window.location.search = params.toString();
    }

    function escapeHtml(str) {
        return (str || '').replace(/[&<>"']/g, function (m) {
            return {
                '&': '&amp;',
                '<': '&lt;',
                '>': '&gt;',
                '"': '&quot;',
                "'": '&#39;'
            }[m];
        });
    }

})();
