const noticeArea = document.getElementById('journal-live');
let previous = Number(noticeArea.dataset.last);

async function checkNotices() {
    if (document.hidden) return;
    try {
        const reply = await fetch('/so-lien-lac?handler=NewNotices&after=' + previous, {
            headers: { Accept: 'application/json' }, cache: 'no-store'
        });
        if (!reply.ok || reply.redirected) return;
        const notices = await reply.json();
        for (const notice of notices) {
            if (notice.id <= previous) continue;
            previous = notice.id;
            const item = document.createElement('p');
            item.className = 'notice';
            item.textContent = notice.title + '. ' + notice.body;
            noticeArea.prepend(item);
            if (noticeArea.children.length > 5) noticeArea.lastElementChild.remove();
        }
    } catch {
        // The next poll retries after the connection is restored.
    }
}

setInterval(checkNotices, 8000);

const subnavLinks = Array.from(document.querySelectorAll('.school-subnav a'));
if (subnavLinks.length > 0) {
    const syncSubnav = (activeHash) => {
        const matched = subnavLinks.find(a => a.hash === activeHash) || subnavLinks[0];
        for (const a of subnavLinks) {
            if (a === matched) a.setAttribute('aria-current', 'location');
            else a.removeAttribute('aria-current');
        }
    };
    window.addEventListener('hashchange', () => syncSubnav(location.hash));
    for (const link of subnavLinks) {
        link.addEventListener('click', () => syncSubnav(link.hash));
    }
    syncSubnav(location.hash);
}
