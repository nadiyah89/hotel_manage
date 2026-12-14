(function () {
  function ensureContainer() {
    let container = document.getElementById("toast-container");
    if (!container) {
      container = document.createElement("div");
      container.id = "toast-container";
      container.setAttribute("aria-live", "polite");
      container.setAttribute("aria-atomic", "true");
      document.body.appendChild(container);
    }
    return container;
  }

  function show(type, message, title) {
    const container = ensureContainer();
    const toast = document.createElement("div");
    toast.className = `toast toast-${type || "info"}`;
    toast.setAttribute("role", "alert");
    toast.innerHTML = `<button type="button" class="toast-close-button" aria-label="Dismiss alert" style="float:right;background:none;border:none;font-size:1.15rem;line-height:1;cursor:pointer;color:#9e9083;padding:0 0 0 8px;margin-top:-2px;">&times;</button>${title ? `<span class="toast-title">${title}</span>` : ""}<span class="toast-message">${message || ""}</span>`;
    const closeBtn = toast.querySelector(".toast-close-button");
    if (closeBtn) {
      closeBtn.addEventListener("click", (e) => {
        e.stopPropagation();
        toast.remove();
      });
    }
    toast.addEventListener("click", () => toast.remove());
    container.appendChild(toast);
    window.setTimeout(() => { if (toast.parentNode) toast.remove(); }, 5000);
    return toast;
  }

  window.toastr = window.toastr || {
    options: {},
    success: (message, title) => show("success", message, title),
    error: (message, title) => show("error", message, title),
    warning: (message, title) => show("warning", message, title),
    info: (message, title) => show("info", message, title)
  };
})();
