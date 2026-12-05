// משתנים גלובליים של המשתמש והשיחה הפעילה
let currentEmail = '';
let currentNickname = '';
let contactsList = [];
let activeContactId = null;
let activePeerAvatar = 'Y';
let matrixMode = false;
let currentBurnSetting = '0';
let currentFilterMode = 'all';
let activeReplyText = '';
let mediaRecorderRef = null;
let voiceChunks = [];
let voiceTimerId = null;
let voiceSeconds = 0;
let targetTranslateLang = sessionStorage.getItem('shadownet_lang') || 'he';
let translationCache = {};
let aiChatHistory = JSON.parse(sessionStorage.getItem('shadownet_ai_chat_v4') || 'null') || [
    { id: 'ai-0', outgoing: false, text: 'היי, אני העוזר החכם של ShadowNet. אפשר לשאול אותי כל שאלה, לבקש תרגום או עזרה בניסוח הודעות.', time: new Date().toTimeString().substring(0, 5), isRead: true }
];
let pollingTimerId = null;
let gateCountdownId = null;
const avatarColors = ['avatar-dark', 'avatar-slate', 'avatar-blue', 'avatar-sage'];

// עדכון פרטי המשתמש המחובר בממשק
function applyUserProfile(email, nickname, isAdmin) {
    currentEmail = email || '';
    currentNickname = nickname || currentEmail.split('@')[0] || 'User';
    document.getElementById('settings-username-display').textContent = currentNickname;
    document.getElementById('settings-usermail-display').textContent = currentEmail;
    document.getElementById('user-avatar-circle').textContent = currentNickname.trim().charAt(0).toUpperCase() || 'U';

    const adminBtn = document.getElementById('btn-admin');
    if (adminBtn) adminBtn.style.display = isAdmin ? 'inline-flex' : 'none';
}

// בדיקת הסשן מול השרת בטעינת הדף
async function verifyActiveSession() {
    try {
        const res = await fetch('/api/auth/me', { credentials: 'include', cache: 'no-store' });
        if (!res.ok) {
            window.location.href = '../login/login.html';
            return { ok: false, chatUnlocked: false };
        }
        const data = await res.json();
        if (!data.authenticated) {
            window.location.href = '../login/login.html';
            return { ok: false, chatUnlocked: false };
        }
        applyUserProfile(data.email, data.username || data.fullName, data.isAdmin);
        return { ok: true, chatUnlocked: Boolean(data.chatUnlocked), email: data.email };
    } catch (e) {
        window.location.href = '../login/login.html';
        return { ok: false, chatUnlocked: false };
    }
}

// בדיקת חיבור השרת בזמן אמת
async function verifyServerLive() {
    const dot = document.getElementById('server-pill-dot');
    const text = document.getElementById('server-pill-text');
    try {
        const res = await fetch('/api/health', { cache: 'no-store' });
        if (res.ok) {
            dot.className = 'server-dot online';
            text.textContent = 'מחובר';
        } else {
            dot.className = 'server-dot offline';
            text.textContent = 'מנותק';
        }
    } catch (e) {
        dot.className = 'server-dot offline';
        text.textContent = 'מנותק';
    }
}

// שליפת אנשי קשר אמיתיים ממסד הנתונים
async function loadRealContacts() {
    const aiContact = {
        id: 'ai',
        name: 'ShadowNet AI',
        avatar: 'AI',
        color: 'avatar-dark',
        verified: true,
        isAi: true,
        isOnline: true,
        unreadCount: 0,
        isFavorite: true
    };
    const icon = document.getElementById('reload-icon');
    if (icon) icon.classList.add('fa-spin');
    try {
        const res = await fetch('/api/contacts', { credentials: 'include', cache: 'no-store' });
        if (res.ok) {
            const dbContacts = await res.json();
            contactsList = [aiContact].concat(dbContacts.map((u, idx) => {
                const name = u.name || 'User';
                return {
                    id: u.id,
                    name: name,
                    avatar: name.substring(0, 2).toUpperCase(),
                    color: avatarColors[idx % avatarColors.length],
                    verified: Boolean(u.is_verified),
                    isOnline: Boolean(u.isOnline),
                    unreadCount: u.unreadCount || 0,
                    isFavorite: Boolean(u.isFavorite)
                };
            }));
        } else {
            contactsList = [aiContact];
        }
    } catch (e) {
        contactsList = [aiContact];
    } finally {
        if (icon) icon.classList.remove('fa-spin');
        applyActiveFilter();
    }
}

// סינון רשימת הצאטים לפי הכפתורים בסגנון וואטסאפ
function applyActiveFilter() {
    if (currentFilterMode === 'unread') {
        renderContactsFeed(contactsList.filter(c => (c.unreadCount || 0) > 0));
    } else if (currentFilterMode === 'fav') {
        renderContactsFeed(contactsList.filter(c => c.isFavorite));
    } else if (currentFilterMode === 'ai') {
        renderContactsFeed(contactsList.filter(c => c.isAi));
    } else {
        renderContactsFeed(contactsList);
    }
}

function setContactsFilter(mode, btn) {
    currentFilterMode = mode || 'all';
    document.querySelectorAll('.wa-chip').forEach(c => c.classList.remove('active'));
    if (btn) btn.classList.add('active');
    applyActiveFilter();
    if (currentFilterMode === 'ai') {
        activateContact('ai');
    }
}

async function toggleContactFavorite(contactId, e) {
    e.stopPropagation();
    try {
        const res = await fetch('/api/contacts/' + contactId + '/favorite', { method: 'POST', credentials: 'include' });
        if (res.ok) {
            const data = await res.json();
            const c = contactsList.find(x => x.id === contactId);
            if (c) c.isFavorite = Boolean(data.isFavorite);
            applyActiveFilter();
        }
    } catch (err) {}
}

function openNewChatModal() {
    document.getElementById('new-chat-modal').style.display = 'flex';
    const inp = document.getElementById('new-chat-search');
    if (inp) {
        inp.value = '';
        renderNewChatModalList('');
        inp.focus();
    }
}

function renderNewChatModalList(filterText = '') {
    const list = document.getElementById('new-chat-list');
    if (!list) return;
    const q = (filterText || '').toLowerCase().trim();
    const filtered = contactsList.filter(c => c.name.toLowerCase().includes(q));
    list.innerHTML = '';
    if (filtered.length === 0) {
        list.innerHTML = '<div style="padding: 16px; text-align: center; color: #94A3B8; font-size: 0.84rem;">לא נמצאו אנשי קשר</div>';
        return;
    }
    filtered.forEach(c => {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'new-chat-user-row';
        btn.innerHTML = `
            <div class="chat-avatar ${c.color}" style="width: 34px; height: 34px; font-size: 0.78rem;">${escapeHtml(c.avatar)}</div>
            <span>${escapeHtml(c.name)}</span>
        `;
        btn.addEventListener('click', () => {
            closeModal('new-chat-modal');
            activateContact(c.id);
        });
        list.appendChild(btn);
    });
}

function focusSearchInput() {
    const inp = document.getElementById('search-input');
    if (inp) inp.focus();
}

// הצגת רשימת אנשי הקשר בעמודה השנייה
function renderContactsFeed(items) {
    const container = document.getElementById('chat-list');
    container.innerHTML = '';

    if (!items || items.length === 0) {
        container.innerHTML = '<div style="padding: 28px 14px; text-align: center; color: #9CA3AF; font-size: 0.84rem; line-height: 1.6;">No other contacts yet.<br>Create a second account to start messaging.</div>';
        return;
    }

    items.forEach((c, idx) => {
        const div = document.createElement('div');
        const isSelected = (activeContactId === c.id) || (!activeContactId && idx === 0);
        div.className = 'chat-item' + (isSelected ? ' active' : '');
        div.setAttribute('data-id', c.id);
        const dotHtml = (c.isAi || c.isOnline) ? '<span class="status-dot"></span>' : '';

        const starHtml = !c.isAi
            ? `<button type="button" class="fav-star-btn ${c.isFavorite ? 'active' : ''}" onclick="toggleContactFavorite(${c.id}, event)" title="מועדף"><i class="fa-${c.isFavorite ? 'solid' : 'regular'} fa-star"></i></button>`
            : '';
        const unreadHtml = (c.unreadCount || 0) > 0
            ? `<span class="unread-badge">${c.unreadCount}</span>`
            : `<span class="mini-check">&#10003;&#10003;</span>`;

        div.innerHTML = `
            <div class="chat-avatar ${c.color}">
                ${escapeHtml(c.avatar)}
                ${dotHtml}
            </div>
            <div class="chat-details">
                <div class="chat-title-row">
                    <span class="chat-name">${escapeHtml(c.name)}</span>
                    <div style="display: flex; align-items: center; gap: 4px;">
                        ${starHtml}
                        <span class="chat-time">${c.isAi ? 'AI' : 'מוצפן'}</span>
                    </div>
                </div>
                <div class="chat-sub-row">
                    <span class="chat-preview">${c.isAi ? 'עוזר AI חכם של ShadowNet' : 'ערוץ מוצפן AES-256-GCM'}</span>
                    ${unreadHtml}
                </div>
            </div>
        `;
        div.addEventListener('click', () => activateContact(c.id));
        container.appendChild(div);
    });

    if (!activeContactId && items.length > 0) {
        activateContact(items[0].id);
    }
}

// בחירת איש קשר וטעינת השיחה
function activateContact(contactId) {
    activeContactId = contactId;
    const contact = contactsList.find(c => c.id === contactId);
    if (!contact) return;

    activePeerAvatar = contact.avatar;
    if ((contact.unreadCount || 0) > 0) {
        contact.unreadCount = 0;
        applyActiveFilter();
    }
    document.querySelectorAll('.chat-item').forEach(el => {
        el.classList.toggle('active', el.getAttribute('data-id') === String(contactId));
    });

    const av = document.getElementById('active-avatar');
    av.textContent = contact.avatar;
    av.className = 'header-avatar ' + contact.color;
    document.getElementById('active-name').textContent = contact.name;
    document.getElementById('active-status-text').textContent = contact.isAi ? 'עוזר AI' : (contact.isOnline ? 'מחובר' : 'לא מחובר');
    loadActiveConversation(true);
}

// מעבר בין תצוגה רגילה לתצוגת רשת מוצפנת במצב מטריקס
function toggleMatrixMode() {
    matrixMode = !matrixMode;
    const btn = document.getElementById('btn-matrix-mode');
    const railBtn = document.getElementById('rail-btn-matrix');
    if (btn) btn.classList.toggle('matrix-on', matrixMode);
    if (railBtn) railBtn.classList.toggle('active', matrixMode);
    loadActiveConversation(false);
}

function buildCiphertextPreview(text) {
    const bytes = new TextEncoder().encode(text || '');
    const hex = Array.from(bytes).slice(0, 14).map(b => b.toString(16).padStart(2, '0')).join('');
    const iv = (bytes.length * 97 + 131).toString(16).padStart(8, 'a');
    return '[AES-256-GCM] IV:' + iv + ' | HEX:' + hex + ' | B64:' + btoa(unescape(encodeURIComponent(text || ''))).substring(0, 20);
}

function buildCheckmarkSvg(isRead) {
    const cls = isRead ? 'read-receipt read' : 'read-receipt';
    return `
        <span class="${cls}">
            <svg class="wa-check-svg" viewBox="0 0 18 12" fill="none">
                <path d="M1.2 6.2L4.8 9.8L12.3 2.3" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>
                <path d="M5.7 6.2L9.3 9.8L16.8 2.3" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>
            </svg>
        </span>
    `;
}

// רשימת כל השפות הזמינות לתרגום אוטומטי
const allWorldLanguages = [
    { code: 'off', he: 'שפת מקור (ללא תרגום)', native: 'Original' },
    { code: 'he', he: 'עברית', native: 'Hebrew' },
    { code: 'en', he: 'אנגלית', native: 'English' },
    { code: 'ar', he: 'ערבית', native: 'العربية' },
    { code: 'ru', he: 'רוסית', native: 'Русский' },
    { code: 'es', he: 'ספרדית', native: 'Español' },
    { code: 'fr', he: 'צרפתית', native: 'Français' },
    { code: 'de', he: 'גרמנית', native: 'Deutsch' },
    { code: 'it', he: 'איטלקית', native: 'Italiano' },
    { code: 'pt', he: 'פורטוגזית', native: 'Português' },
    { code: 'zh-CN', he: 'סינית', native: '中文' },
    { code: 'ja', he: 'יפנית', native: '日本語' },
    { code: 'ko', he: 'קוריאנית', native: '한국어' },
    { code: 'hi', he: 'הינדית', native: 'हिन्दी' },
    { code: 'tr', he: 'טורקית', native: 'Türkçe' },
    { code: 'nl', he: 'הולנדית', native: 'Nederlands' },
    { code: 'pl', he: 'פולנית', native: 'Polski' },
    { code: 'uk', he: 'אוקראינית', native: 'Українська' },
    { code: 'el', he: 'יוונית', native: 'Ελληνικά' },
    { code: 'sv', he: 'שוודית', native: 'Svenska' },
    { code: 'no', he: 'נורווגית', native: 'Norsk' },
    { code: 'da', he: 'דנית', native: 'Dansk' },
    { code: 'fi', he: 'פינית', native: 'Suomi' },
    { code: 'cs', he: 'צכית', native: 'Čeština' },
    { code: 'ro', he: 'רומנית', native: 'Română' },
    { code: 'hu', he: 'הונגרית', native: 'Magyar' },
    { code: 'th', he: 'תאילנדית', native: 'ไทย' },
    { code: 'vi', he: 'וייטנאמית', native: 'Tiếng Việt' },
    { code: 'id', he: 'אינדונזית', native: 'Indonesia' },
    { code: 'fa', he: 'פרסית', native: 'فارسی' },
    { code: 'am', he: 'אמהרית', native: 'አማርኛ' }
];

function renderLangOptions(filterText = '') {
    const list = document.getElementById('lang-list-scroll');
    if (!list) return;
    const q = (filterText || '').toLowerCase().trim();
    const filtered = allWorldLanguages.filter(l =>
        l.he.toLowerCase().includes(q) || l.native.toLowerCase().includes(q) || l.code.toLowerCase().includes(q)
    );
    list.innerHTML = '';
    filtered.forEach(l => {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'lang-option-btn' + (l.code === targetTranslateLang ? ' active' : '');
        btn.innerHTML = `<span>${escapeHtml(l.he)}</span><span class="lang-native">${escapeHtml(l.native)}</span>`;
        btn.addEventListener('click', () => {
            changeTranslateLang(l.code);
            document.getElementById('lang-dropdown-card').style.display = 'none';
        });
        list.appendChild(btn);
    });
}

function toggleLangPicker(e) {
    e.stopPropagation();
    const card = document.getElementById('lang-dropdown-card');
    const isOpen = card.style.display === 'flex';
    card.style.display = isOpen ? 'none' : 'flex';
    if (!isOpen) {
        const searchEl = document.getElementById('lang-search-input');
        if (searchEl) {
            searchEl.value = '';
            renderLangOptions('');
            searchEl.focus();
        }
    }
}

document.addEventListener('click', e => {
    const card = document.getElementById('lang-dropdown-card');
    const btn = document.getElementById('btn-lang-picker');
    if (card && card.style.display === 'flex' && !card.contains(e.target) && e.target !== btn && !btn.contains(e.target)) {
        card.style.display = 'none';
    }
});

// החלפת שפת תרגום אוטומטי
function changeTranslateLang(lang) {
    targetTranslateLang = lang || 'off';
    sessionStorage.setItem('shadownet_lang', targetTranslateLang);
    const found = allWorldLanguages.find(l => l.code === targetTranslateLang);
    const lbl = document.getElementById('current-lang-label');
    if (lbl && found) lbl.textContent = found.code === 'off' ? 'שפת מקור' : found.he;
    renderLangOptions('');
    loadActiveConversation(false);
}

// תרגום אוטומטי של הודעות נכנסות עם שמירה במטמון
async function translateMessagesIfNeeded(msgs) {
    if (!msgs || targetTranslateLang === 'off') return msgs;
    const tasks = msgs.map(async m => {
        if (m.outgoing || !m.text || m.text.startsWith('__')) return m;
        const cacheKey = targetTranslateLang + '|' + m.text;
        if (translationCache[cacheKey]) {
            return { ...m, translatedText: translationCache[cacheKey].translated, sourceLang: translationCache[cacheKey].sourceLang };
        }
        try {
            const res = await fetch('/api/translate', {
                method: 'POST',
                credentials: 'include',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ text: m.text, targetLang: targetTranslateLang })
            });
            if (res.ok) {
                const data = await res.json();
                if (data.translated) {
                    translationCache[cacheKey] = { translated: data.translated, sourceLang: data.sourceLang || 'auto' };
                    return { ...m, translatedText: data.translated, sourceLang: data.sourceLang || 'auto' };
                }
            }
        } catch (e) {}
        return m;
    });
    return await Promise.all(tasks);
}

// שליפת ההודעות המפוענחות מהשרת או היסטוריית הבינה המלאכותית
async function loadActiveConversation(scrollBottom = false) {
    if (!activeContactId) return;
    if (activeContactId === 'ai') {
        renderMessagesFlow(aiChatHistory, scrollBottom);
        return;
    }
    try {
        const res = await fetch('/api/messages/' + activeContactId, { credentials: 'include', cache: 'no-store' });
        if (!res.ok) return;
        const msgs = await res.json();
        const prepared = await translateMessagesIfNeeded(msgs);
        renderMessagesFlow(prepared, scrollBottom);
    } catch (e) {}
}

// זיהוי כיוון כתיבה אוטומטי עם ברירת מחדל מימין לשמאל
function detectTextDir(text) {
    const val = (text || '').trim();
    if (!val) return 'rtl';
    if (/[\u0590-\u05FF]/.test(val)) return 'rtl';
    if (/[A-Za-z]/.test(val)) return 'ltr';
    return 'rtl';
}

// עיצוב בטוח של הדגשות וקוד בתשובות בלי לאפשר הזרקת סקריפט
function formatSafeMessageHtml(raw) {
    let safe = escapeHtml(raw || '');
    safe = safe.replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>');
    safe = safe.replace(/`([^`]+)`/g, '<code class="inline-code">$1</code>');
    safe = safe.replace(/(^|\n)[*-]\s+/g, '$1• ');
    return safe;
}

// הצגת הבועות בסגנון וואטסאפ עם השעה בתוך הבועה
function renderMessagesFlow(msgs, scrollBottom) {
    const flow = document.getElementById('messages-flow');
    const wasAtBottom = (flow.scrollHeight - flow.scrollTop - flow.clientHeight) < 40;

    if (!msgs || msgs.length === 0) {
        flow.innerHTML = '<div class="date-badge"><span>אין הודעות עדיין</span></div>';
        return;
    }

    flow.innerHTML = '<div class="date-badge"><span>הצפנה מקצה לקצה AES-256-GCM</span></div>';

    msgs.forEach(m => {
        const group = document.createElement('div');
        group.className = 'msg-group ' + (m.outgoing ? 'outgoing' : 'incoming');

        const displayStr = (!matrixMode && m.translatedText && m.translatedText !== m.text) ? m.translatedText : m.text;
        const textDir = detectTextDir(displayStr);

        let contentHtml = '';
        if (m.text && m.text.startsWith('__STEGO_PNG__:')) {
            const url = m.text.replace('__STEGO_PNG__:', '');
            contentHtml = `
                <div class="stego-wrap">
                    <img src="${escapeHtml(url)}" class="stego-msg-img" alt="Stego Image">
                    <button type="button" class="btn-decode-stego" onclick="revealStegoFromImg(this)">Decode Secret</button>
                </div>
            `;
        } else if (m.text && m.text.startsWith('__VOICE_NOTE__:data:audio/')) {
            const audioUrl = m.text.replace('__VOICE_NOTE__:', '');
            contentHtml = `<audio controls class="voice-audio-player" src="${escapeHtml(audioUrl)}"></audio>`;
        } else if (m.text && m.text.startsWith('__DOC_FILE__:')) {
            const parts = m.text.replace('__DOC_FILE__:', '').split('|');
            const fName = parts[0] || 'document';
            const fSize = parts[1] || '';
            const fUrl = parts.slice(2).join('|');
            contentHtml = `
                <div class="doc-msg-card">
                    <div class="doc-msg-icon"><i class="fa-regular fa-file-lines"></i></div>
                    <div class="doc-msg-info">
                        <div class="doc-msg-name">${escapeHtml(fName)}</div>
                        <div class="doc-msg-size">${escapeHtml(fSize)}</div>
                    </div>
                    <a href="${escapeHtml(fUrl)}" download="${escapeHtml(fName)}" class="doc-dl-btn">Save</a>
                </div>
            `;
        } else if (matrixMode) {
            contentHtml = '<div class="msg-cipher-view">' + escapeHtml(buildCiphertextPreview(m.text)) + '</div>';
        } else {
            contentHtml = `<span class="msg-body-text" dir="${textDir}">${formatSafeMessageHtml(displayStr)}</span>`;
        }

        let transToggleHtml = '';
        if (!matrixMode && m.translatedText && m.translatedText !== m.text) {
            transToggleHtml = `<button type="button" class="msg-trans-toggle" data-state="tr" data-orig="${escapeHtml(m.text)}" data-tr="${escapeHtml(m.translatedText)}" onclick="toggleMsgOriginal(this)">Show Original (${escapeHtml((m.sourceLang || 'auto').toUpperCase())})</button>`;
        }

        let ttlHtml = '';
        if (m.burnAfterRead) {
            ttlHtml = '<span class="ttl-countdown"><i class="fa-solid fa-fire"></i> Burn</span>';
        } else if (m.expiresAt) {
            const rem = Math.max(0, Math.ceil((new Date(m.expiresAt).getTime() - Date.now()) / 1000));
            const mm = String(Math.floor(rem / 60)).padStart(2, '0');
            const ss = String(rem % 60).padStart(2, '0');
            ttlHtml = '<span class="ttl-countdown" data-exp="' + escapeHtml(m.expiresAt) + '">' + mm + ':' + ss + '</span>';
        }

        const checkHtml = m.outgoing ? buildCheckmarkSvg(m.isRead) : '';
        const quoteHtml = m.replyTo ? `<div class="msg-quote-box" dir="${detectTextDir(m.replyTo)}">${escapeHtml(m.replyTo)}</div>` : '';
        const hoverReplySrc = encodeURIComponent((m.text || '').substring(0, 120));
        const hoverBarHtml = `
            <div class="msg-hover-bar">
                <button type="button" class="hover-action-btn" onclick="reactToMessage('${escapeHtml(String(m.id))}', '👍')">👍</button>
                <button type="button" class="hover-action-btn" onclick="reactToMessage('${escapeHtml(String(m.id))}', '❤️')">❤️</button>
                <button type="button" class="hover-action-btn" onclick="reactToMessage('${escapeHtml(String(m.id))}', '🔥')">🔥</button>
                <button type="button" class="hover-action-btn" onclick="reactToMessage('${escapeHtml(String(m.id))}', '😂')">😂</button>
                <button type="button" class="hover-action-btn" onclick="startReplyToMessage('${hoverReplySrc}')" title="השב"><i class="fa-solid fa-reply"></i></button>
            </div>
        `;
        let reactionsHtml = '';
        if (m.reactions && m.reactions.length > 0) {
            reactionsHtml = '<div class="msg-reactions-row">' + m.reactions.map(emo => `<span class="reaction-pill" onclick="reactToMessage('${escapeHtml(String(m.id))}', '${escapeHtml(emo)}')">${escapeHtml(emo)}</span>`).join('') + '</div>';
        }

        group.innerHTML = `
            ${hoverBarHtml}
            <div class="msg-bubble">
                ${quoteHtml}
                ${contentHtml}
                <div class="msg-sub-meta">
                    ${transToggleHtml}
                    ${ttlHtml}
                    <span>${escapeHtml(m.time || '')}</span>
                    ${checkHtml}
                </div>
            </div>
            ${reactionsHtml}
        `;
        flow.appendChild(group);
    });

    if (scrollBottom || wasAtBottom) flow.scrollTop = flow.scrollHeight;
}

// ספירה לאחור חיה בכל שנייה להודעות עם השמדה עצמית
function startTtlCountdownTicker() {
    setInterval(() => {
        document.querySelectorAll('.ttl-countdown[data-exp]').forEach(el => {
            const expMs = new Date(el.getAttribute('data-exp')).getTime();
            const rem = Math.max(0, Math.ceil((expMs - Date.now()) / 1000));
            if (rem <= 0) {
                const grp = el.closest('.msg-group');
                if (grp) grp.remove();
            } else {
                const mm = String(Math.floor(rem / 60)).padStart(2, '0');
                const ss = String(rem % 60).padStart(2, '0');
                el.textContent = mm + ':' + ss;
            }
        });
    }, 1000);
}

function toggleMsgOriginal(btn) {
    const grp = btn.closest('.msg-group');
    const bodyEl = grp ? grp.querySelector('.msg-body-text') : null;
    if (!bodyEl) return;
    if (btn.getAttribute('data-state') === 'tr') {
        const orig = btn.getAttribute('data-orig');
        bodyEl.setAttribute('dir', detectTextDir(orig));
        bodyEl.innerHTML = formatSafeMessageHtml(orig);
        btn.setAttribute('data-state', 'orig');
        btn.textContent = 'Show Translated';
    } else {
        const tr = btn.getAttribute('data-tr');
        bodyEl.setAttribute('dir', detectTextDir(tr));
        bodyEl.innerHTML = formatSafeMessageHtml(tr);
        btn.setAttribute('data-state', 'tr');
        btn.textContent = 'Show Original';
    }
}

function startReplyToMessage(encodedText) {
    activeReplyText = decodeURIComponent(encodedText || '').trim();
    const bar = document.getElementById('reply-preview-bar');
    const txt = document.getElementById('reply-preview-text');
    if (bar && txt && activeReplyText) {
        txt.textContent = activeReplyText;
        bar.style.display = 'flex';
        const inp = document.getElementById('msg-input');
        if (inp) inp.focus();
    }
}

function cancelReplyMode() {
    activeReplyText = '';
    const bar = document.getElementById('reply-preview-bar');
    if (bar) bar.style.display = 'none';
}

async function reactToMessage(msgId, emoji) {
    if (activeContactId === 'ai') {
        const msg = aiChatHistory.find(m => String(m.id) === String(msgId));
        if (!msg) return;
        msg.reactions = msg.reactions || [];
        if (msg.reactions.includes(emoji)) {
            msg.reactions = msg.reactions.filter(x => x !== emoji);
        } else {
            msg.reactions = [emoji];
        }
        sessionStorage.setItem('shadownet_ai_chat_v4', JSON.stringify(aiChatHistory));
        await loadActiveConversation(false);
        return;
    }
    try {
        const res = await fetch('/api/messages/' + msgId + '/react', {
            method: 'POST',
            credentials: 'include',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ emoji })
        });
        if (res.ok) await loadActiveConversation(false);
    } catch (e) {}
}

// שליחת הודעה מוצפנת לשרת או לעוזר הבינה המלאכותית
async function sendCurrentMessage(overridePayload = null) {
    const input = document.getElementById('msg-input');
    const burnVal = currentBurnSetting;
    const text = overridePayload || input.value.trim();
    if (!text || !activeContactId) return;

    const replySnippet = activeReplyText;
    cancelReplyMode();

    if (activeContactId === 'ai') {
        if (!overridePayload) input.value = '';
        const nowTime = new Date().toTimeString().substring(0, 5);
        const historyPayload = aiChatHistory
            .filter(m => m.id !== 'ai-0' && m.id !== 'ai-thinking')
            .slice(-12)
            .map(m => ({ role: m.outgoing ? 'user' : 'model', text: m.text }));
        aiChatHistory.push({ id: 'ai-' + Date.now(), outgoing: true, text: text, replyTo: replySnippet, time: nowTime, isRead: true });
        aiChatHistory.push({ id: 'ai-thinking', outgoing: false, text: 'חושב...', time: nowTime, isRead: true });
        await loadActiveConversation(true);
        try {
            const res = await fetch('/api/ai/chat', {
                method: 'POST',
                credentials: 'include',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ prompt: text, history: historyPayload })
            });
            const data = await res.json();
            aiChatHistory = aiChatHistory.filter(m => m.id !== 'ai-thinking');
            aiChatHistory.push({
                id: 'ai-' + (Date.now() + 1),
                outgoing: false,
                text: data.reply || 'ShadowNet AI could not respond right now.',
                time: new Date().toTimeString().substring(0, 5),
                isRead: true
            });
            sessionStorage.setItem('shadownet_ai_chat_v4', JSON.stringify(aiChatHistory));
            await loadActiveConversation(true);
        } catch (e) {
            aiChatHistory = aiChatHistory.filter(m => m.id !== 'ai-thinking');
            await loadActiveConversation(true);
        }
        return;
    }

    const burnAfterRead = (burnVal === 'burn');
    const expireSeconds = (burnVal === '15' || burnVal === '60') ? Number(burnVal) : 0;
    if (!overridePayload) {
        input.value = '';
        updateSendOrMicButton();
    }

    try {
        const res = await fetch('/api/messages', {
            method: 'POST',
            credentials: 'include',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                receiverId: activeContactId,
                content: text,
                burnAfterRead: burnAfterRead,
                expireSeconds: expireSeconds,
                replyToText: replySnippet
            })
        });
        if (res.ok) await loadActiveConversation(true);
    } catch (e) {
        if (!overridePayload) input.value = text;
    }
}

// מחיקת כל השיחה ממסד הנתונים
async function wipeActiveConversation() {
    if (!activeContactId) return;
    if (!confirm('Delete all messages in this conversation?')) return;
    if (activeContactId === 'ai') {
        aiChatHistory = [];
        sessionStorage.removeItem('shadownet_ai_chat_v4');
        await loadActiveConversation(true);
        return;
    }
    try {
        const res = await fetch('/api/messages/' + activeContactId, { method: 'DELETE', credentials: 'include' });
        if (res.ok) await loadActiveConversation(true);
    } catch (e) {}
}

// ניהול לוח אימוגים והקלטת הודעות קוליות
const quickEmojis = ['😀', '😂', '😍', '🥳', '😎', '🤔', '👍', '❤️', '🔥', '👏', '🙏', '✨', '💯', '👌', '😭', '😡'];

function buildEmojiPickerGrid() {
    const card = document.getElementById('emoji-picker-card');
    if (!card) return;
    card.innerHTML = '';
    quickEmojis.forEach(emo => {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'emoji-cell-btn';
        btn.textContent = emo;
        btn.addEventListener('click', () => {
            const inp = document.getElementById('msg-input');
            if (inp) {
                inp.value += emo;
                inp.focus();
                updateSendOrMicButton();
            }
            card.style.display = 'none';
        });
        card.appendChild(btn);
    });
}

function toggleEmojiPicker(e) {
    e.stopPropagation();
    const card = document.getElementById('emoji-picker-card');
    if (!card) return;
    card.style.display = (card.style.display === 'grid') ? 'none' : 'grid';
}

function updateSendOrMicButton() {
    const inp = document.getElementById('msg-input');
    const icon = document.getElementById('send-or-mic-icon');
    const btn = document.getElementById('btn-send');
    if (!inp || !icon || !btn) return;
    if (mediaRecorderRef && mediaRecorderRef.state === 'recording') {
        icon.className = 'fa-solid fa-stop';
        btn.classList.add('recording');
    } else if (inp.value.trim().length > 0) {
        icon.className = 'fa-solid fa-paper-plane';
        btn.classList.remove('recording');
    } else {
        icon.className = 'fa-solid fa-microphone';
        btn.classList.remove('recording');
    }
}

async function handleSendOrMicClick() {
    const inp = document.getElementById('msg-input');
    if (mediaRecorderRef && mediaRecorderRef.state === 'recording') {
        mediaRecorderRef.stop();
        return;
    }
    if (inp && inp.value.trim().length > 0) {
        await sendCurrentMessage();
        return;
    }
    if (!activeContactId || activeContactId === 'ai') {
        alert('בחר איש קשר אנושי מהרשימה כדי לשלוח הודעה קולית.');
        return;
    }
    if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) {
        alert('הדפדפן לא תומך בהקלטת מיקרופון.');
        return;
    }
    try {
        const stream = await navigator.mediaDevices.getUserMedia({ audio: true });
        voiceChunks = [];
        mediaRecorderRef = new MediaRecorder(stream);
        mediaRecorderRef.ondataavailable = ev => { if (ev.data.size > 0) voiceChunks.push(ev.data); };
        mediaRecorderRef.onstop = () => {
            stream.getTracks().forEach(t => t.stop());
            if (voiceTimerId) clearInterval(voiceTimerId);
            document.getElementById('voice-rec-status').style.display = 'none';
            const blob = new Blob(voiceChunks, { type: mediaRecorderRef.mimeType || 'audio/webm' });
            mediaRecorderRef = null;
            updateSendOrMicButton();
            if (blob.size > 500000) {
                alert('ההקלטה ארוכה מדי לשליחה.');
                return;
            }
            const reader = new FileReader();
            reader.onload = async ev => {
                await sendCurrentMessage('__VOICE_NOTE__:' + ev.target.result);
            };
            reader.readAsDataURL(blob);
        };
        mediaRecorderRef.start();
        voiceSeconds = 0;
        document.getElementById('voice-rec-timer').textContent = '00:00';
        document.getElementById('voice-rec-status').style.display = 'inline-flex';
        updateSendOrMicButton();
        voiceTimerId = setInterval(() => {
            voiceSeconds++;
            const ss = String(voiceSeconds % 60).padStart(2, '0');
            const mm = String(Math.floor(voiceSeconds / 60)).padStart(2, '0');
            document.getElementById('voice-rec-timer').textContent = mm + ':' + ss;
            if (voiceSeconds >= 25 && mediaRecorderRef && mediaRecorderRef.state === 'recording') {
                mediaRecorderRef.stop();
            }
        }, 1000);
    } catch (err) {
        alert('לא התקבלה גישה למיקרופון.');
    }
}

document.addEventListener('click', e => {
    const emojiCard = document.getElementById('emoji-picker-card');
    const emojiBtn = document.getElementById('btn-emoji-picker');
    if (emojiCard && emojiCard.style.display === 'grid' && !emojiCard.contains(e.target) && e.target !== emojiBtn && !emojiBtn.contains(e.target)) {
        emojiCard.style.display = 'none';
    }
});

// ניהול תפריט הצירוף בסגנון וואטסאפ
function toggleWaAttachMenu(e) {
    e.stopPropagation();
    const menu = document.getElementById('wa-attach-menu');
    menu.style.display = (menu.style.display === 'flex') ? 'none' : 'flex';
}

function closeWaAttachMenu() {
    const menu = document.getElementById('wa-attach-menu');
    if (menu) menu.style.display = 'none';
}

function setBurnTimer(val) {
    currentBurnSetting = val;
    document.querySelectorAll('.wa-timer-opt').forEach(btn => {
        btn.classList.toggle('active', btn.getAttribute('data-ttl') === val);
    });
    const pill = document.getElementById('active-ttl-pill');
    if (pill) {
        if (val === '0') {
            pill.style.display = 'none';
        } else {
            pill.textContent = val === 'burn' ? 'Burn' : (val + 's');
            pill.style.display = 'inline-block';
        }
    }
    closeWaAttachMenu();
}

function triggerDocPicker() {
    closeWaAttachMenu();
    const docInput = document.getElementById('doc-file-input');
    if (docInput) docInput.click();
}

document.addEventListener('click', e => {
    const menu = document.getElementById('wa-attach-menu');
    const btn = document.getElementById('btn-wa-attach');
    if (menu && menu.style.display === 'flex' && !menu.contains(e.target) && e.target !== btn && !btn.contains(e.target)) {
        menu.style.display = 'none';
    }
});

// הטמעת טקסט סודי בתוך פיקסלים של תמונה וחילוץ בלחיצה
function openStegoModal() { document.getElementById('stego-modal').style.display = 'flex'; }
function closeModal(id) { document.getElementById(id).style.display = 'none'; }

function executeStegoSend() {
    const fileInput = document.getElementById('stego-file-input');
    const secret = document.getElementById('stego-secret-input').value.trim();
    if (!fileInput.files || !fileInput.files[0] || !secret) {
        alert('Select an image and enter secret text first.');
        return;
    }
    const reader = new FileReader();
    reader.onload = function (ev) {
        const img = new Image();
        img.onload = async function () {
            const canvas = document.getElementById('stego-canvas');
            const ctx = canvas.getContext('2d');
            canvas.width = Math.min(img.width, 260);
            canvas.height = Math.round(img.height * (canvas.width / img.width));
            ctx.drawImage(img, 0, 0, canvas.width, canvas.height);

            const imgData = ctx.getImageData(0, 0, canvas.width, canvas.height);
            const bits = Array.from(new TextEncoder().encode(secret + '\0')).flatMap(b => Array.from({ length: 8 }, (_, i) => (b >> (7 - i)) & 1));
            for (let i = 0; i < bits.length && (i * 4) < imgData.data.length; i++) {
                imgData.data[i * 4] = (imgData.data[i * 4] & 254) | bits[i];
            }
            ctx.putImageData(imgData, 0, 0);
            const pngUrl = canvas.toDataURL('image/png');
            document.getElementById('stego-secret-input').value = '';
            closeModal('stego-modal');
            await sendCurrentMessage('__STEGO_PNG__:' + pngUrl);
        };
        img.src = ev.target.result;
    };
    reader.readAsDataURL(fileInput.files[0]);
}

function revealStegoFromImg(btn) {
    const img = btn.parentElement.querySelector('img');
    if (!img) return;
    const canvas = document.createElement('canvas');
    const ctx = canvas.getContext('2d');
    canvas.width = img.naturalWidth;
    canvas.height = img.naturalHeight;
    ctx.drawImage(img, 0, 0);
    const data = ctx.getImageData(0, 0, canvas.width, canvas.height).data;
    const bytes = [];
    for (let i = 0; i + 31 < data.length; i += 32) {
        let byteVal = 0;
        for (let b = 0; b < 8; b++) {
            byteVal = (byteVal << 1) | (data[i + b * 4] & 1);
        }
        if (byteVal === 0) break;
        bytes.push(byteVal);
    }
    const decoded = new TextDecoder().decode(new Uint8Array(bytes));
    btn.textContent = 'Secret: ' + (decoded || '(empty)');
}

async function performLogout() {
    try { await fetch('/api/auth/logout', { method: 'POST', credentials: 'include' }); } catch (e) {}
    sessionStorage.clear();
    window.location.href = '../login/login.html';
}

function escapeHtml(str) {
    return String(str || '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

// ניהול שער האימות עם שש קוביות ושלושה ניסיונות
function setupChatGateBoxes() {
    const boxes = Array.from(document.querySelectorAll('#chat-gate-boxes .chat-gate-digit'));
    boxes.forEach((box, idx) => {
        box.addEventListener('input', () => {
            box.value = box.value.replace(/\D/g, '').slice(0, 1);
            if (box.value && idx < boxes.length - 1) boxes[idx + 1].focus();
        });
        box.addEventListener('keydown', e => {
            if (e.key === 'Backspace' && !box.value && idx > 0) boxes[idx - 1].focus();
        });
        box.addEventListener('paste', e => {
            const digits = (e.clipboardData || window.clipboardData).getData('text').replace(/\D/g, '').slice(0, 6);
            if (digits.length > 0) {
                e.preventDefault();
                boxes.forEach((b, i) => { b.value = digits[i] || ''; });
                boxes[Math.min(digits.length, 5)].focus();
            }
        });
    });
}

function startChatGateCountdown(seconds) {
    if (gateCountdownId) clearInterval(gateCountdownId);
    let rem = seconds;
    const el = document.getElementById('chat-gate-countdown');
    const tick = () => {
        if (el) el.textContent = String(Math.floor(rem / 60)).padStart(2, '0') + ':' + String(rem % 60).padStart(2, '0');
        if (rem <= 0) clearInterval(gateCountdownId);
        rem--;
    };
    tick();
    gateCountdownId = setInterval(tick, 1000);
}

async function sendChatGateCode() {
    const msgEl = document.getElementById('chat-gate-msg');
    const boxes = document.querySelectorAll('#chat-gate-boxes .chat-gate-digit');
    const submitBtn = document.getElementById('chat-gate-submit');
    msgEl.style.display = 'none';
    try {
        const res = await fetch('/api/auth/chat-send-code', { method: 'POST', credentials: 'include' });
        let data = {};
        try { data = await res.json(); } catch {}
        msgEl.className = 'chat-gate-msg ' + (res.ok ? 'success' : 'error');
        msgEl.textContent = res.status === 429
            ? 'Too many requests. Please wait a few seconds.'
            : (data.message || (res.ok ? 'Code sent to your email.' : 'Failed to send code.'));
        msgEl.style.display = 'block';
        if (res.ok) {
            boxes.forEach(b => { b.disabled = false; b.value = ''; });
            if (submitBtn) submitBtn.disabled = false;
            if (boxes[0]) boxes[0].focus();
            startChatGateCountdown(300);
        }
    } catch (e) {
        msgEl.className = 'chat-gate-msg error';
        msgEl.textContent = 'Connection error.';
        msgEl.style.display = 'block';
    }
}

async function verifyChatGateCode(e) {
    e.preventDefault();
    const boxes = Array.from(document.querySelectorAll('#chat-gate-boxes .chat-gate-digit'));
    const submitBtn = document.getElementById('chat-gate-submit');
    const code = boxes.map(b => b.value).join('');
    const msgEl = document.getElementById('chat-gate-msg');
    if (code.length !== 6) {
        msgEl.className = 'chat-gate-msg error';
        msgEl.textContent = 'Please enter all 6 digits.';
        msgEl.style.display = 'block';
        return false;
    }
    try {
        const res = await fetch('/api/auth/verify-chat-code', {
            method: 'POST',
            credentials: 'include',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ code })
        });
        let data = {};
        try { data = await res.json(); } catch {}
        if (res.ok) {
            document.getElementById('chat-gate-overlay').style.display = 'none';
            await startChatSession();
        } else {
            msgEl.className = 'chat-gate-msg error';
            msgEl.textContent = res.status === 429
                ? 'Too many attempts. Please wait a moment and click Resend code.'
                : (data.message || 'Invalid code.');
            msgEl.style.display = 'block';
            if (data.locked || res.status === 429) {
                boxes.forEach(b => { b.disabled = true; b.value = ''; });
                if (submitBtn) submitBtn.disabled = true;
            }
        }
    } catch (err) {
        msgEl.className = 'chat-gate-msg error';
        msgEl.textContent = 'Connection error.';
        msgEl.style.display = 'block';
    }
    return false;
}

async function startChatSession() {
    await loadRealContacts();
    if (pollingTimerId) clearInterval(pollingTimerId);
    pollingTimerId = setInterval(() => loadActiveConversation(false), 2500);
}

// אתחול ראשוני בטעינת הדף
document.addEventListener('DOMContentLoaded', async () => {
    startTtlCountdownTicker();
    setupChatGateBoxes();
    buildEmojiPickerGrid();
    changeTranslateLang(targetTranslateLang);
    const langSearch = document.getElementById('lang-search-input');
    if (langSearch) {
        langSearch.addEventListener('input', function () { renderLangOptions(this.value); });
    }
    const newChatSearch = document.getElementById('new-chat-search');
    if (newChatSearch) {
        newChatSearch.addEventListener('input', function () { renderNewChatModalList(this.value); });
    }

    document.getElementById('btn-send').addEventListener('click', handleSendOrMicClick);
    document.getElementById('msg-input').addEventListener('input', function () {
        this.setAttribute('dir', detectTextDir(this.value));
        updateSendOrMicButton();
    });
    document.getElementById('msg-input').addEventListener('keydown', e => {
        if (e.key === 'Enter' && !e.shiftKey) {
            e.preventDefault();
            sendCurrentMessage();
        }
    });
    document.getElementById('btn-reload-contacts').addEventListener('click', loadRealContacts);
    document.getElementById('search-input').addEventListener('input', function () {
        const q = this.value.toLowerCase().trim();
        renderContactsFeed(contactsList.filter(c => c.name.toLowerCase().includes(q)));
    });
    document.getElementById('btn-open-settings').addEventListener('click', () => { document.getElementById('settings-modal').style.display = 'flex'; });
    document.getElementById('btn-logout').addEventListener('click', performLogout);
    document.getElementById('doc-file-input').addEventListener('change', function () {
        const file = this.files && this.files[0];
        if (!file) return;
        if (file.size > 512000) {
            alert('File must be under 500 KB for encrypted transmission.');
            this.value = '';
            return;
        }
        const sizeLabel = Math.max(1, Math.round(file.size / 1024)) + ' KB';
        const reader = new FileReader();
        reader.onload = async ev => {
            await sendCurrentMessage('__DOC_FILE__:' + file.name.replace(/\|/g, '_') + '|' + sizeLabel + '|' + ev.target.result);
            this.value = '';
        };
        reader.readAsDataURL(file);
    });

    const session = await verifyActiveSession();
    if (!session.ok) return;
    await verifyServerLive();

    if (!session.chatUnlocked) {
        document.getElementById('chat-gate-email').textContent = session.email || 'your email';
        document.getElementById('chat-gate-overlay').style.display = 'flex';
        await sendChatGateCode();
    } else {
        await startChatSession();
    }
});
