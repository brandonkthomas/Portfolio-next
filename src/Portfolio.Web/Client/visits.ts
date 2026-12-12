// Counts this browser toward the all-time visitor total at most once per window. localStorage is shared by every
// tab, so opening several pages or tabs counts once; the server also counts each network address once per window.
const storageKey = "portfolio-visit-counted-at";
const windowMilliseconds = 3 * 60 * 60 * 1000;

export function recordVisit(): void {
    // Automated browsers (headless test runners, crawlers that execute scripts) identify themselves here
    if (navigator.webdriver || typeof navigator.sendBeacon !== "function") {
        return;
    }

    try {
        const last = Number(localStorage.getItem(storageKey));
        if (Number.isFinite(last) && last > 0 && Date.now() - last < windowMilliseconds) {
            return;
        }

        if (navigator.sendBeacon("/api/visit")) {
            localStorage.setItem(storageKey, String(Date.now()));
        }
    } catch {
        // Storage can be unavailable (private modes, blocked site data); the server-side window still applies
    }
}
