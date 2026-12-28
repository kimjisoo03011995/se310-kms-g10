(() => {
    const app = document.getElementById('assistant-app');
    if (!app) return;

    const csrfToken = app.dataset.csrf || '';
    const csrfHeader = app.dataset.csrfHeader || 'X-CSRF-TOKEN';
    const maxLen = Number(app.dataset.maxLength || '500');

    const log = document.getElementById('assistant-log');
    const form = document.getElementById('assistant-form');
    const input = document.getElementById('assistant-input');
    const sendBtn = document.getElementById('assistant-send');
    const resetBtn = document.getElementById('assistant-reset');
    const status = document.getElementById('assistant-status');
    const charCount = document.getElementById('assistant-char-count');
    const defaultHint = status ? status.textContent : '';

    const updateCharCount = () => {
        if (charCount) charCount.textContent = `${input.value.length} / ${maxLen}`;
    };
    input.addEventListener('input', updateCharCount);
    input.addEventListener('keydown', (e) => {
        if ((e.ctrlKey || e.metaKey) && e.key === 'Enter') {
            e.preventDefault();
            form.requestSubmit();
        }
    });
    updateCharCount();

    const appendMessage = ({ role, text, isUser, isFallback, sessionReset, toolsCalled, references }) => {
        const article = document.createElement('article');
        article.className = 'assistant-msg ' + (isUser ? 'assistant-user' : 'assistant-bot');
        if (isFallback) article.classList.add('assistant-fallback');

        const heading = document.createElement('p');
        heading.className = 'assistant-role';
        heading.textContent = role;
        article.appendChild(heading);

        const body = document.createElement('p');
        body.className = 'message';
        body.textContent = text;
        article.appendChild(body);

        if (sessionReset) {
            const note = document.createElement('p');
            note.className = 'assistant-meta';
            note.textContent = 'Phiên trước đã hết hạn, hệ thống đã mở phiên hội thoại mới.';
            article.appendChild(note);
        }

        if (Array.isArray(toolsCalled) && toolsCalled.length > 0) {
            const meta = document.createElement('p');
            meta.className = 'assistant-meta';
            meta.textContent = 'Nguồn tra cứu: ' + toolsCalled.join(', ');
            article.appendChild(meta);
        }

        if (Array.isArray(references) && references.length > 0) {
            const list = document.createElement('ul');
            list.className = 'assistant-refs';
            for (const ref of references) {
                if (!ref || typeof ref.url !== 'string' || !ref.url.startsWith('/')) continue;
                const li = document.createElement('li');
                const link = document.createElement('a');
                link.href = ref.url;
                link.textContent = ref.title + ' (' + ref.code + ')';
                li.appendChild(link);
                list.appendChild(li);
            }
            if (list.children.length > 0) article.appendChild(list);
        }

        log.appendChild(article);
        log.scrollTop = log.scrollHeight;
    };

    const setBusy = (busy, text) => {
        sendBtn.disabled = busy;
        resetBtn.disabled = busy;
        input.disabled = busy;
        status.textContent = text || defaultHint;
    };

    document.querySelectorAll('.assistant-chip').forEach((btn) => {
        btn.addEventListener('click', () => {
            input.value = btn.dataset.prompt || '';
            updateCharCount();
            input.focus();
        });
    });

    form.addEventListener('submit', (event) => window.kmsSubmitOnce(event, async () => {
        event.preventDefault();
        const message = input.value.trim();
        if (!message) {
            status.textContent = 'Hãy nhập câu hỏi.';
            return;
        }
        if (message.length > maxLen) {
            status.textContent = `Câu hỏi tối đa ${maxLen} ký tự.`;
            return;
        }

        appendMessage({ role: 'Bạn', text: message, isUser: true });
        input.value = '';
        updateCharCount();
        setBusy(true, 'Đang tra cứu quy trình...');

        try {
            const response = await fetch('/api/assistant/ask', {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    [csrfHeader]: csrfToken
                },
                body: JSON.stringify({ message })
            });

            if (response.status === 401) {
                window.location.href = '/Account/Login';
                return;
            }

            const payload = await response.json().catch(() => null);
            if (!response.ok || !payload) {
                appendMessage({
                    role: 'Trợ lý KMS',
                    text: (payload && payload.message) || 'Không gửi được câu hỏi. Vui lòng thử lại.',
                    isFallback: true
                });
                return;
            }

            appendMessage({
                role: 'Trợ lý KMS',
                text: payload.reply,
                isFallback: Boolean(payload.isFallback),
                sessionReset: Boolean(payload.sessionReset),
                toolsCalled: payload.toolsCalled,
                references: payload.references
            });
        } catch {
            appendMessage({
                role: 'Trợ lý KMS',
                text: 'Không kết nối được tới máy chủ. Vui lòng thử lại sau.',
                isFallback: true
            });
        } finally {
            setBusy(false, '');
            input.focus();
        }
    }));

    resetBtn.addEventListener('click', async () => {
        setBusy(true, 'Đang tạo phiên mới...');
        try {
            const response = await fetch('/api/assistant/reset', {
                method: 'POST',
                headers: { [csrfHeader]: csrfToken }
            });
            if (response.ok) {
                log.innerHTML = '';
                appendMessage({
                    role: 'Trợ lý KMS',
                    text: 'Đã tạo cuộc trò chuyện mới. Bạn muốn hỏi về quy trình nào?'
                });
            }
        } finally {
            setBusy(false, '');
            input.focus();
        }
    });
})();
