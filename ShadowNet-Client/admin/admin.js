// כתובת שרת המערכת בזמן אמת
const API_BASE = (window.location.port === '5000' || window.location.port === '7000') ? window.location.origin : 'http://localhost:5000';

// מערך לשמירת רשימת המשתמשים שהתקבלה מהשרת
let allUsers = [];

// פונקציית עזר לניקוי תווים מסוכנים למניעת התקפות XSS
function escapeHtml(text) {
    // יצירת אלמנט זמני לקידוד בטוח
    const div = document.createElement('div');
    // השמת הטקסט כטקסט פשוט ולא כקוד HTML
    div.textContent = String(text ?? '');
    // החזרת המחרוזת המקודדת והבטוחה כולל גרשיים למאפייני HTML
    return div.innerHTML.replace(/"/g, '&quot;').replace(/'/g, '&#39;');
}

// בדיקת הרשאת מנהל מול השרת בעת טעינת העמוד
async function checkAdminAccessAndLoadProfile() {
    try {
        // שליחת בקשה לשרת לאימות זהות והרשאת מנהל מהעוגייה
        const res = await fetch(`${API_BASE}/api/auth/me`, { credentials: 'include' });
        // אם המשתמש אינו מחובר מעבירים לדף הכניסה
        if (!res.ok) {
            // מעבר לדף התחברות
            window.location.href = '../login/login.html';
            // החזרת שקר
            return false;
        }

        // פענוח תשובת השרת
        const data = await res.json();
        // בדיקה שהמשתמש מחובר והוא המנהל המורשה
        if (!data.authenticated || !data.isAdmin) {
            // הודעת חסימה למשתמש רגיל
            alert('אין הרשאת מנהל לצפייה בדף זה');
            // מעבר לדף הצאט הרגיל
            window.location.href = '../dashboard/dashboard.html';
            // החזרת שקר
            return false;
        }

        // שליפת אלמנט שם המנהל
        const nameEl = document.getElementById('adminFullName');
        // שליפת אלמנט אימייל המנהל
        const emailEl = document.getElementById('adminEmailDisplay');
        // שליפת אלמנט האות באוואטר
        const avatarEl = document.getElementById('adminAvatar');
        // קביעת שם תצוגה נקי
        const displayName = data.fullName || data.username || 'מנהל מערכת';

        // הצגת השם בתפריט הצד
        if (nameEl) nameEl.innerText = displayName;
        // הצגת האימייל בתפריט הצד
        if (emailEl) emailEl.innerText = data.email || '';
        // הצגת האות הראשונה בעיגול
        if (avatarEl) avatarEl.innerText = displayName.charAt(0).toUpperCase();
        // החזרת אישור כניסה
        return true;
    } catch (e) {
        // מעבר לדף הכניסה במקרה של תקלת תקשורת
        window.location.href = '../login/login.html';
        // החזרת שקר
        return false;
    }
}

// החלפת מסך בין טבלת המשתמשים לבין סטטוס השרת
function switchView(viewName) {
    // שליפת פאנל הטבלה
    const usersPanel = document.getElementById('view-users-panel');
    // שליפת פאנל הסטטוס
    const statusPanel = document.getElementById('view-status-panel');
    // שליפת כפתור תפריט משתמשים
    const navUsers = document.getElementById('nav-users');
    // שליפת כפתור תפריט סטטוס
    const navStatus = document.getElementById('nav-status');
    // שליפת אלמנט כותרת הדף העליונה
    const titleEl = document.getElementById('currentViewTitle');

    // הסתרת שני המסכים לפני הצגת המסך הנבחר
    if (usersPanel) usersPanel.style.display = 'none';
    if (statusPanel) statusPanel.style.display = 'none';
    // איפוס סימון הכפתור הפעיל בתפריט
    if (navUsers) navUsers.classList.remove('active');
    if (navStatus) navStatus.classList.remove('active');

    // אם נבחר מסך ניהול המשתמשים
    if (viewName === 'users') {
        // הצגת פאנל הטבלה
        if (usersPanel) usersPanel.style.display = 'block';
        // סימון כפתור משתמשים כפעיל
        if (navUsers) navUsers.classList.add('active');
        // עדכון כותרת הדף
        if (titleEl) titleEl.innerText = 'ניהול משתמשים';
    } else if (viewName === 'status') {
        // הצגת פאנל הסטטוס
        if (statusPanel) statusPanel.style.display = 'block';
        // סימון כפתור סטטוס כפעיל
        if (navStatus) navStatus.classList.add('active');
        // עדכון כותרת הדף
        if (titleEl) titleEl.innerText = 'סטטוס שרת ותשתיות';
        // בדיקת חיבור חיה של השרת ומדידת זמן תגובה
        checkSystemStatus();
    }
}

// עדכון מספרי המשתמשים בכרטיסים העליונים
function updateDashboardStats(users) {
    // ספירת סך כל המשתמשים
    const total = users.length;
    // ספירת המשתמשים שכבר התחברו
    const online = users.filter(u => u.is_online).length;

    // שליפת אלמנט סך המשתמשים בכרטיס
    const totalEl = document.getElementById('totalUsersCount');
    // שליפת אלמנט הפעילים בכרטיס
    const onlineEl = document.getElementById('onlineUsersCount');
    // שליפת אלמנט הספירה בתפריט הצד
    const navCountEl = document.getElementById('navUsersCount');

    // עדכון המספרים במסך
    if (totalEl) totalEl.innerText = total;
    if (onlineEl) onlineEl.innerText = online;
    if (navCountEl) navCountEl.innerText = total;
}

// עיצוב תאריך ושעה בצורה קריאה וברורה
function formatDate(dateString) {
    // אם אין תאריך מחזירים מקף פשוט
    if (!dateString) return '-';
    // המרת המחרוזת לאובייקט תאריך
    const d = new Date(dateString);
    // אם התאריך אינו תקין מחזירים אותו כמו שהוא
    if (isNaN(d.getTime())) return dateString;

    // חילוץ יום עם שתי ספרות
    const day = String(d.getDate()).padStart(2, '0');
    // חילוץ חודש עם שתי ספרות
    const month = String(d.getMonth() + 1).padStart(2, '0');
    // חילוץ שנה מלאה
    const year = d.getFullYear();
    // חילוץ שעה
    const hours = String(d.getHours()).padStart(2, '0');
    // חילוץ דקות
    const minutes = String(d.getMinutes()).padStart(2, '0');
    // חיבור לפורמט אחיד ונקי
    return `${day}/${month}/${year} ${hours}:${minutes}`;
}

// בנייה והצגה של שורות הטבלה בעברית מלאה
function renderUsers(users) {
    // שליפת גוף הטבלה
    const tableBody = document.getElementById('usersTableBody');
    // שליפת מונה התוצאות
    const shownCountEl = document.getElementById('shownUsersCount');
    // יציאה אם הטבלה לא קיימת בדף
    if (!tableBody) return;

    // ניקוי שורות קודמות
    tableBody.innerHTML = '';
    // עדכון כמות המשתמשים המוצגת
    if (shownCountEl) shownCountEl.innerText = users.length;

    // אם אין משתמשים מציגים הודעה נקייה במרכז הטבלה
    if (!users || users.length === 0) {
        // שורת מידע ריקה
        tableBody.innerHTML = '<tr><td colspan="8" style="text-align: center; color: var(--text-muted); padding: 32px;">לא נמצאו משתמשים להצגה</td></tr>';
        // סיום הפונקציה
        return;
    }

    // מעבר על כל משתמש ובניית השורה שלו
    users.forEach(user => {
        // קביעת שם משתמש להצגה
        const displayUsername = user.username || (user.email ? user.email.split('@')[0] : 'user');
        // קביעת שם מלא להצגה
        const displayFullName = user.full_name || displayUsername;
        // חישוב האות הראשונה לאוואטר
        const firstLetter = displayUsername.charAt(0).toUpperCase();

        // הכנת תג מצב חיבור בעברית
        const statusBadge = user.is_online
            ? '<span class="badge-pill success"><span class="status-dot-sm green"></span> מחובר</span>'
            : '<span class="badge-pill neutral"><span class="status-dot-sm gray"></span> לא מחובר</span>';

        // הכנת תג אימות אימייל בעברית
        const isVerified = user.is_verified !== false;
        const verificationBadge = isVerified
            ? '<span class="badge-pill success"><i class="fa-solid fa-check"></i> מאומת</span>'
            : '<span class="badge-pill warning"><i class="fa-regular fa-clock"></i> ממתין</span>';

        // ניקוי כל נתוני המשתמש לפני הכנסה לטבלה למניעת XSS
        const safeId = escapeHtml(user.id);
        const safeFirstLetter = escapeHtml(firstLetter);
        const safeFullName = escapeHtml(displayFullName);
        const safeUsername = escapeHtml(displayUsername);
        const safeEmail = escapeHtml(user.email);
        const safeLastLogin = escapeHtml(formatDate(user.last_login || user.lastLogin));
        const safeCreatedAt = escapeHtml(formatDate(user.created_at || user.createdAt));

        // יצירת שורה חדשה בטבלה
        const row = document.createElement('tr');
        // מילוי תאי השורה בנתונים הנקיים
        row.innerHTML = `
            <td class="cell-id">#${safeId}</td>
            <td>
                <div class="user-cell">
                    <div class="avatar-circle">${safeFirstLetter}</div>
                    <div class="user-info-text">
                        <span class="user-full-name">${safeFullName}</span>
                        <span class="user-username" dir="ltr" style="text-align: right;">@${safeUsername}</span>
                    </div>
                </div>
            </td>
            <td class="cell-email" dir="ltr" style="text-align: right;">${safeEmail}</td>
            <td>${verificationBadge}</td>
            <td>${statusBadge}</td>
            <td><span class="enc-badge" dir="ltr">PBKDF2</span></td>
            <td class="cell-date" title="${safeLastLogin}">${safeCreatedAt}</td>
            <td style="text-align: center;">
                <div class="action-buttons-group">
                    <button class="btn-icon-action edit" onclick="openEditModal(${Number(user.id)})" title="עריכת שם">
                        <i class="fa-solid fa-pen"></i>
                    </button>
                    <button class="btn-icon-action delete" onclick="deleteUser(${Number(user.id)})" title="מחיקת משתמש">
                        <i class="fa-regular fa-trash-can"></i>
                    </button>
                </div>
            </td>
        `;
        // הוספת השורה לגוף הטבלה
        tableBody.appendChild(row);
    });

    // עדכון הכרטיסים העליונים לפי הרשימה
    updateDashboardStats(allUsers);
}

// שליפת רשימת המשתמשים מהשרת עם העוגייה המאובטחת
async function fetchUsers() {
    // שליפת גוף הטבלה
    const tableBody = document.getElementById('usersTableBody');
    // שליפת אייקון הרענון
    const refreshIco = document.getElementById('refreshIcon');
    // הפעלת סיבוב האייקון בזמן טעינה
    if (refreshIco) refreshIco.classList.add('fa-spin');

    // הצגת הודעת טעינה אם עדיין אין נתונים
    if (tableBody && allUsers.length === 0) {
        // שורת טעינה זמנית
        tableBody.innerHTML = '<tr><td colspan="8" style="text-align: center; color: var(--text-muted); padding: 32px;"><i class="fa-solid fa-spinner fa-spin"></i> טוען נתונים מהשרת...</td></tr>';
    }

    try {
        // שליחת בקשה מאומתת לשרת בלי שמירה במטמון הדפדפן
        const response = await fetch(`${API_BASE}/api/users`, { credentials: 'include', cache: 'no-store' });
        // אם אין הרשאה מחזירים לדף הכניסה
        if (response.status === 401 || response.status === 403) {
            // מעבר לדף התחברות
            window.location.href = '../login/login.html';
            // עצירה
            return;
        }
        // זריקת שגיאה אם השרת לא החזיר תשובה תקינה
        if (!response.ok) {
            // יצירת שגיאה עם קוד המצב
            throw new Error(`שגיאת שרת ${response.status}`);
        }

        // פענוח רשימת המשתמשים
        const data = await response.json();
        // שמירת המערך בזיכרון
        allUsers = Array.isArray(data) ? data : (data.value || []);
        // הצגת המשתמשים בטבלה
        renderUsers(allUsers);
    } catch (err) {
        // הצגת הודעת שגיאה נקייה בטבלה במקרה של תקלה
        if (tableBody) {
            // שימוש בניקוי טקסט למניעת הזרקת קוד
            tableBody.innerHTML = `<tr><td colspan="8" style="text-align: center; color: var(--red-text); padding: 32px;">שגיאה בטעינת נתונים ${escapeHtml(err.message)}</td></tr>`;
        }
    } finally {
        // עצירת סיבוב האייקון בסיום
        if (refreshIco) refreshIco.classList.remove('fa-spin');
    }
}

// חיבור תיבת החיפוש לסינון מיידי של המשתמשים
function setupSearch() {
    // שליפת תיבת החיפוש
    const searchInput = document.getElementById('userSearch');
    // יציאה אם לא קיימת
    if (!searchInput) return;

    // האזנה לכל הקלדה בתיבה
    searchInput.addEventListener('input', function (e) {
        // ניקוי מונח החיפוש
        const term = e.target.value.toLowerCase().trim();
        // אם התיבה ריקה מציגים את כל המשתמשים
        if (!term) {
            // רינדור מלא
            renderUsers(allUsers);
            // יציאה
            return;
        }

        // סינון לפי שם מלא אימייל כינוי או מזהה
        const filtered = allUsers.filter(user => {
            // שם משתמש באותיות קטנות
            const username = (user.username || '').toLowerCase();
            // אימייל באותיות קטנות
            const email = (user.email || '').toLowerCase();
            // שם מלא באותיות קטנות
            const fullName = (user.full_name || '').toLowerCase();
            // מזהה כטקסט
            const id = (user.id || '').toString();
            // בדיקה אם אחד מהשדות מכיל את החיפוש
            return username.includes(term) || email.includes(term) || fullName.includes(term) || id.includes(term);
        });

        // הצגת התוצאות המסוננות בלבד
        renderUsers(filtered);
    });
}

// מחיקת משתמש ממסד הנתונים לאחר אישור מנהל
async function deleteUser(userId) {
    // בקשת אישור פשוטה מהמנהל לפני מחיקה
    if (!confirm(`האם אתה בטוח שברצונך למחוק את משתמש #${userId} מהמערכת`)) {
        // ביטול אם המנהל התחרט
        return;
    }

    try {
        // שליחת בקשת מחיקה מאומתת לשרת
        const response = await fetch(`${API_BASE}/api/users/${userId}`, {
            // שיטת מחיקה
            method: 'DELETE',
            // צירוף עוגיית המנהל
            credentials: 'include'
        });

        // קריאת תשובת השרת
        const data = await response.json();
        // אם המחיקה הצליחה מרעננים את הטבלה
        if (response.ok && data.success) {
            // טעינה מחדש של הרשימה
            await fetchUsers();
            // הודעת אישור צפה
            showToast('המשתמש נמחק מהמערכת');
        } else {
            // הצגת סיבת השגיאה
            alert(data.message || 'שגיאה במחיקת המשתמש');
        }
    } catch (err) {
        // הצגת הודעה במקרה של תקלת תקשורת
        alert('שגיאת תקשורת מול השרת');
    }
}

// בדיקת תקינות השרת ומדידת זמן תגובה אמיתי
async function checkSystemStatus() {
    // שליפת אלמנט מצב השרת
    const socketStatusDisplay = document.getElementById('socketStatusDisplay');
    // שליפת אלמנט מצב מסד הנתונים
    const dbStatusDisplay = document.getElementById('dbStatusDisplay');
    // שליפת כרטיס הסטטוס העליון
    const kpiDbStatus = document.getElementById('kpiDbStatus');
    // שליפת תצוגת זמן התגובה
    const latencyEl = document.getElementById('serverLatencyDisplay');
    // שליפת תגית הסטטוס בכותרת הדף
    const headerPill = document.getElementById('headerStatusPill');
    // שליפת הנקודה בכותרת הדף
    const headerDot = document.getElementById('headerStatusDot');
    // שליפת הטקסט בכותרת הדף
    const headerText = document.getElementById('headerStatusText');

    // מדידת זמן התחלה לפני הפנייה לשרת
    const startTime = performance.now();

    try {
        // פנייה לנקודת הבדיקה של השרת
        const response = await fetch(`${API_BASE}/api/health`, { cache: 'no-store' });
        // חישוב זמן התגובה באלפיות שנייה
        const latencyMs = Math.max(1, Math.round(performance.now() - startTime));

        // אם השרת ענה בתקינות
        if (response.ok) {
            // סימון ירוק בעברית לשרת ולמסד במסך התשתיות
            if (socketStatusDisplay) socketStatusDisplay.innerHTML = '<span class="status-dot-sm green"></span> מחובר ותקין';
            // סימון ירוק למסד
            if (dbStatusDisplay) dbStatusDisplay.innerHTML = '<span class="status-dot-sm green"></span> מחובר ותקין';
            // עדכון הכרטיס העליון
            if (kpiDbStatus) {
                kpiDbStatus.innerText = 'מחובר';
                kpiDbStatus.style.color = 'var(--green-text)';
            }
            // הצגת זמן התגובה האמיתי
            if (latencyEl) latencyEl.innerText = `${latencyMs} ms`;
            // עדכון תגית הכותרת העליונה
            if (headerPill) headerPill.classList.remove('offline');
            if (headerDot) headerDot.className = 'status-dot-sm green';
            if (headerText) headerText.innerText = 'שרת פעיל';
        } else {
            // זריקת שגיאה אם התשובה לא תקינה
            throw new Error('Offline');
        }
    } catch (err) {
        // סימון אדום בעברית אם השרת מנותק
        if (socketStatusDisplay) socketStatusDisplay.innerHTML = '<span class="status-dot-sm red"></span> מנותק';
        // סימון אדום למסד
        if (dbStatusDisplay) dbStatusDisplay.innerHTML = '<span class="status-dot-sm red"></span> מנותק';
        // עדכון הכרטיס העליון
        if (kpiDbStatus) {
            kpiDbStatus.innerText = 'מנותק';
            kpiDbStatus.style.color = 'var(--red-text)';
        }
        // איפוס זמן תגובה
        if (latencyEl) latencyEl.innerText = '-- ms';
        // עדכון תגית הכותרת העליונה למצב מנותק
        if (headerPill) headerPill.classList.add('offline');
        if (headerDot) headerDot.className = 'status-dot-sm red';
        if (headerText) headerText.innerText = 'שרת מנותק';
    }
}

// הצגת הודעת חיווי צפה וקצרה למנהל
function showToast(message) {
    // שליפת אלמנט ההודעה הצפה
    const toast = document.getElementById('adminToast');
    // יציאה אם האלמנט לא קיים
    if (!toast) return;

    // הצבת הטקסט הנקי בהודעה
    toast.innerText = message;
    // הצגת ההודעה על המסך
    toast.style.display = 'block';
    // הסתרת ההודעה אוטומטית אחרי שתי שניות וחצי
    setTimeout(() => {
        // הסתרה נקייה
        toast.style.display = 'none';
    }, 2500);
}

// רענון מלא של הטבלה ושל סטטוס השרת בלחיצת כפתור
async function refreshAllData() {
    // שליפת רשימת המשתמשים העדכנית מהמסד
    await fetchUsers();
    // בדיקה מחודשת של חיבור השרת ומדידת זמן תגובה
    await checkSystemStatus();
    // הצגת הודעת אישור שהרענון הושלם
    showToast('הנתונים רועננו בהצלחה');
}

// פתיחת חלון עריכת שם מלא ושם משתמש
function openEditModal(userId) {
    // איתור המשתמש הנבחר מתוך המערך השמור
    const user = allUsers.find(u => Number(u.id) === Number(userId));
    // יציאה אם המשתמש לא נמצא
    if (!user) return;

    // מילוי מזהה המשתמש בשדה הנסתר
    document.getElementById('editUserId').value = user.id;
    // מילוי השם המלא הנוכחי בשדה העריכה
    document.getElementById('editFullName').value = user.full_name || user.username || '';
    // מילוי שם המשתמש הנוכחי בשדה העריכה
    document.getElementById('editUsername').value = user.username || '';
    // הצגת חלון העריכה באמצע המסך
    document.getElementById('editUserModal').style.display = 'flex';
}

// סגירת חלון העריכה
function closeEditModal() {
    // הסתרת החלון הקופץ
    document.getElementById('editUserModal').style.display = 'none';
}

// שמירת השמות החדשים מול השרת ומסד הנתונים
async function saveEditedUser(event) {
    // מניעת רענון של העמוד בעת שליחת הטופס
    event.preventDefault();
    // קריאת מזהה המשתמש מהשדה הנסתר
    const userId = document.getElementById('editUserId').value;
    // קריאת השם המלא החדש
    const fullName = document.getElementById('editFullName').value.trim();
    // קריאת שם המשתמש החדש
    const username = document.getElementById('editUsername').value.trim();
    // שליפת כפתור השמירה
    const saveBtn = document.getElementById('saveEditBtn');

    // נטרול כפתור השמירה בזמן הבקשה
    if (saveBtn) saveBtn.disabled = true;

    try {
        // שליחת בקשת עדכון מאובטחת לשרת עם העוגייה
        const response = await fetch(`${API_BASE}/api/users/${userId}`, {
            // שיטת עדכון
            method: 'PUT',
            // צירוף עוגיית המנהל
            credentials: 'include',
            // הגדרת סוג תוכן JSON
            headers: { 'Content-Type': 'application/json' },
            // שליחת השם המלא והכינוי החדשים
            body: JSON.stringify({ fullName: fullName, username: username })
        });

        // פענוח תשובת השרת
        const data = await response.json();
        // אם העדכון הצליח סוגרים את החלון ומרעננים טבלה
        if (response.ok && data.success) {
            // סגירת חלון העריכה
            closeEditModal();
            // טעינת הנתונים המעודכנים מהמסד
            await fetchUsers();
            // הצגת חיווי הצלחה
            showToast('השם עודכן בהצלחה');
        } else {
            // הצגת שגיאה אם הקלט לא תקין
            alert(data.message || 'שגיאה בעדכון השם');
        }
    } catch (err) {
        // הודעה על תקלת תקשורת
        alert('שגיאת תקשורת מול השרת');
    } finally {
        // החזרת כפתור השמירה לפעולה
        if (saveBtn) saveBtn.disabled = false;
    }
}

// התנתקות מסודרת מפאנל הניהול ומחיקת העוגייה בשרת
async function handleLogout() {
    try {
        // בקשת התנתקות לשרת למחיקת העוגייה
        await fetch(`${API_BASE}/api/auth/logout`, { method: 'POST', credentials: 'include' });
    } catch (e) {
        // המשך ניקוי גם אם השרת לא הגיב
    }

    // ניקוי זיכרון הסשן בדפדפן
    sessionStorage.clear();
    // מעבר חזרה לדף הכניסה
    window.location.href = '../login/login.html';
}

// הפעלה אוטומטית בטעינת העמוד
document.addEventListener('DOMContentLoaded', async () => {
    // אימות הרשאת מנהל מול השרת לפני טעינת נתונים
    const isAllowed = await checkAdminAccessAndLoadProfile();
    // המשך רק אם השרת אישר שהמשתמש הוא המנהל
    if (isAllowed) {
        // הפעלת תיבת החיפוש
        setupSearch();
        // טעינת המשתמשים לטבלה
        fetchUsers();
        // בדיקת מצב השרת
        checkSystemStatus();
    }
});
