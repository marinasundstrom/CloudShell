const latestThreshold = 24;

export function focusSelection(list, returnIndex) {
    if (!list?.isConnected) return;
    if (returnIndex !== null) {
        const row = list.children[returnIndex];
        row?.focus({ preventScroll: true });
        row?.scrollIntoView({ block: "nearest" });
    } else {
        const details = list.parentElement.querySelector(".structured-log-details");
        if (!details) return;
        if (getComputedStyle(list).display === "none") {
            details.focus({ preventScroll: true });
            details.scrollIntoView({ block: "nearest" });
        }
        const match = details.querySelector(".log-detail-message mark");
        if (match) {
            details.scrollTop += match.getBoundingClientRect().top -
                details.getBoundingClientRect().top - details.clientHeight / 2;
        }
    }
}

export function isAtLatest(element) {
    if (!element) {
        return true;
    }

    const distanceFromLatest = element.scrollHeight - element.scrollTop - element.clientHeight;
    return distanceFromLatest <= latestThreshold;
}

export async function scrollToLatest(element) {
    if (!element || !element.isConnected) {
        return false;
    }

    for (let attempt = 0; attempt < 6; attempt++) {
        await nextFrame();
        element.scrollTop = element.scrollHeight - element.clientHeight;
    }

    return isAtLatest(element);
}

export function getScrollHeight(element) {
    return element?.scrollHeight ?? 0;
}

export function preservePrependedScroll(element, previousScrollHeight) {
    if (!element) {
        return;
    }

    element.scrollTop += element.scrollHeight - previousScrollHeight;
}

function nextFrame() {
    return new Promise(resolve => requestAnimationFrame(resolve));
}
