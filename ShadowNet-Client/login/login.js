// כתובת השרת
const API_BASE = (window.location.port === '5000') ? window.location.origin : 'http://localhost:5000';

// הצגת הודעה גלובלית בראש הטופס
function showMessage(text, isError = false) {
    const msgEl = document.getElementById("status-message"); // אלמנט ההודעה
    if (msgEl) {
        msgEl.innerText = text; // טקסט ההודעה
        msgEl.className = "status-msg " + (isError ? "status-error" : "status-success"); // צבע אדום או ירוק
        msgEl.style.display = "block"; // הצגה
    }
}

// בדיקה בעת פתיחת הדף אם הגענו מיד לאחר הרשמה מוצלחת
window.addEventListener('DOMContentLoaded', () => {
    const params = new URLSearchParams(window.location.search);
    if (params.get('registered') === 'true') {
        const email = params.get('email'); // חילוץ האימייל מהכתובת
        if (email) {
            document.getElementById('user-email').value = email; // שתילה בשדה
        }
        showMessage("✓ Registration completed successfully! You can now log in.", false);
    }
});

// בדיקת תקינות אימייל בזמן אמת
function liveValidateLoginEmail(force = false) {
    const el = document.getElementById('user-email'); // שדה האימייל
    const err = document.getElementById('login-email-error'); // אלמנט השגיאה
    const val = el.value.trim(); // הערך הנקי

    if (!val) {
        if (force) { setFieldError(el, err, 'Please enter your email address'); return false; }
        clearField(el, err);
        return true;
    }

    const check = isValidEmail(val); // בדיקה מול פונקציית האימות
    if (!check.ok) {
        setFieldError(el, err, check.msg); // הצגת השגיאה
        return false;
    }
    setFieldOk(el, err); // סימון כתקין
    return true;
}

// בדיקת תקינות סיסמה בזמן אמת לפי כל החוקים המחמירים באנגלית בלבד
function liveValidateLoginPassword(force = false) {
    // שליפת שדה הסיסמה
    const el = document.getElementById('user-password');
    // שליפת אלמנט הודעת השגיאה
    const err = document.getElementById('login-password-error');
    // קריאת ערך הסיסמה
    const val = el.value;

    // בדיקה אם השדה ריק
    if (!val) {
        // הצגת שגיאה רק אם המשתמש לחץ על כפתור השליחה
        if (force) { setFieldError(el, err, 'Please enter your password'); return false; }
        // ניקוי סימונים כשהשדה ריק
        clearField(el, err);
        // החזרת אמת
        return true;
    }

    // בדיקת כל חוקי הסיסמה אנגלית בלבד שמונה תווים ואות גדולה או תו מיוחד
    const check = validatePasswordRules(val);
    // אם הבדיקה נכשלה מציגים הודעה אדומה
    if (!check.ok) {
        // הצגת השגיאה המדויקת
        setFieldError(el, err, check.msg);
        // החזרת שקר
        return false;
    }

    // סימון השדה כתקין בירוק
    setFieldOk(el, err);
    // החזרת אמת
    return true;
}

// שליחת טופס ההתחברות לשרת
async function handleInitialLogin(event) {
    event.preventDefault(); // מניעת רענון הדף

    // בדיקת שני השדות
    const emailOk = liveValidateLoginEmail(true);
    const passOk = liveValidateLoginPassword(true);
    if (!emailOk || !passOk) {
        showMessage("Please fix the highlighted errors above.", true);
        return false;
    }

    const email = document.getElementById("user-email").value.trim(); // קריאת האימייל
    const password = document.getElementById("user-password").value; // קריאת הסיסמה
    const btn = document.getElementById("login-submit-btn"); // כפתור הכניסה

    btn.disabled = true; // נטרול כפתור
    btn.innerText = "Signing in..."; // שינוי טקסט

    try {
        // שליחת בקשה לשרת כולל שמירת עוגיית האבטחה
        const response = await fetch(`${API_BASE}/api/auth/login`, {
            // שיטת שליחה מאובטחת
            method: 'POST',
            // קבלת עוגיית הסשן מהשרת
            credentials: 'include',
            // סוג התוכן הנשלח
            headers: { 'Content-Type': 'application/json' },
            // שליחת האימייל והסיסמה
            body: JSON.stringify({ email: email, password: password })
        });

        const data = await response.json(); // פענוח תשובה

        if (response.ok && data.success) {
            // בדיקה אם השרת דורש אימות דו שלבי לפני כניסה לדשבורד
            if (data.requireOtp) {
                // שמירת האימייל של המשתמש לשלב האימות
                pendingLoginEmail = data.email || email;
                // הצגת האימייל במסך הקוד
                document.getElementById('login-target-email-display').textContent = pendingLoginEmail;
                // הסתרת שלב הסיסמה והצגת שלב הקוד
                document.getElementById('login-form-step1').style.display = 'none';
                document.getElementById('login-form-step2').style.display = 'block';
                // ניקוי והכנת שש תיבות הקוד
                clearLoginOtpBoxes();
                // הפעלת טיימר חמש דקות
                startLoginOtpCountdown();
                // הצגת הודעה שהקוד נשלח
                showMessage(data.message || 'Verification code sent to your email.', false);
                // החזרת הכפתור למצב פעיל
                btn.disabled = false;
                btn.innerText = 'Login to Account';
                // מיקוד על התיבה הראשונה
                const firstBox = document.querySelector('#login-otp-boxes .otp-box-digit');
                if (firstBox) firstBox.focus();
                return false;
            }

            // כניסה ישירה אם הושלמה כבר
            completeLoginRedirect(data, btn);
            return false;
        } else {
            btn.classList.remove('btn-success');
            showMessage("✗ " + (data.message || "Invalid email or password"), true);
            btn.disabled = false;
            btn.innerText = "Login to Account";
        }
    } catch (err) {
        console.error(err);
        btn.classList.remove('btn-success');
        showMessage("✗ Connection error with ShadowNet server: " + err.message, true);
        btn.disabled = false;
        btn.innerText = "Login to Account";
    }

    return false;
}

// משתנים לניהול שלב האימות הדו שלבי בהתחברות
let pendingLoginEmail = '';
let loginOtpTimerSeconds = 300;
let loginOtpTimerInterval = null;

// פונקציה שמעבירה לדשבורד או לאדמין לאחר אימות מוצלח
function completeLoginRedirect(data, btn) {
    // הצגת הודעת הצלחה נקייה
    showMessage(data.message || 'Logged in successfully to ShadowNet.', false);
    // שמירת פרטי תצוגה בסיסיים בסשן
    sessionStorage.setItem('currentUser', JSON.stringify({
        email: data.email,
        userId: data.userId,
        username: data.username,
        fullName: data.fullName
    }));
    // שמירת אימייל וכינוי לתצוגה בדשבורד
    sessionStorage.setItem('userEmail', data.email || '');
    sessionStorage.setItem('userNickname', data.username || data.fullName || '');

    // בדיקה האם זה מנהל המערכת לפי תגובת השרת
    const isAdmin = Boolean(data.isAdmin);
    // עדכון טקסט הכפתור
    if (btn) btn.innerText = 'Redirecting...';

    // מעבר לדף המתאים
    setTimeout(() => {
        if (isAdmin) {
            window.location.href = '../admin/admin.html';
        } else {
            window.location.href = '../dashboard/dashboard.html';
        }
    }, 400);
}

// פונקציה לאימות קוד ה-OTP הדו שלבי מול השרת
async function handleVerifyLoginOtp(event) {
    // מניעת רענון הדף
    event.preventDefault();
    // איסוף שש הספרות מתוך הקוביות
    const code = getLoginEnteredOtp();
    // בדיקה שהוזנו שש ספרות
    if (code.length !== 6) {
        showMessage('Please enter all 6 digits of the verification code.', true);
        return false;
    }

    // שליפת כפתור האימות
    const btn = document.getElementById('login-verify-btn');
    // נטרול כפתור בזמן הבקשה
    btn.disabled = true;
    btn.innerText = 'Verifying...';

    try {
        // שליחת הקוד לשרת לצורך אימות ופתיחת סשן מאובטח
        const response = await fetch(`${API_BASE}/api/auth/verify-login-code`, {
            method: 'POST',
            credentials: 'include',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ email: pendingLoginEmail, code: code })
        });

        // קריאת תשובת השרת
        const data = await response.json();
        // אם הקוד תקין נכנסים למערכת
        if (response.ok && data.success) {
            // עצירת הטיימר
            if (loginOtpTimerInterval) clearInterval(loginOtpTimerInterval);
            // הפניה לדשבורד או לאדמין
            completeLoginRedirect(data, btn);
            return false;
        } else {
            // הצגת הודעת שגיאה וניקוי תיבות הקוד
            showMessage(data.message || 'Invalid or expired verification code.', true);
            clearLoginOtpBoxes();
            // נעילת התיבות והכפתור לאחר שלושה ניסיונות כושלים
            if (data.locked || data.attemptsLeft === 0) {
                document.querySelectorAll('#login-otp-boxes .otp-box-digit').forEach(d => { d.disabled = true; });
                btn.disabled = true;
                btn.innerText = 'Code Locked';
            } else {
                btn.disabled = false;
                btn.innerText = 'Verify & Sign In';
            }
        }
    } catch (err) {
        // הודעה במקרה של תקלת תקשורת
        showMessage('Connection error with ShadowNet server.', true);
        btn.disabled = false;
        btn.innerText = 'Verify & Sign In';
    }

    return false;
}

// שליחה חוזרת של קוד אימות להתחברות
async function resendLoginOtp() {
    // שליפת כפתור השליחה החוזרת
    const resendBtn = document.getElementById('login-resend-btn');
    if (resendBtn) resendBtn.disabled = true;

    try {
        // בקשת קוד חדש מהשרת
        const response = await fetch(`${API_BASE}/api/auth/resend-code`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ email: pendingLoginEmail, purpose: 'login' })
        });
        const data = await response.json();
        if (response.ok && data.success) {
            // פתיחת התיבות והכפתור מחדש עבור הקוד החדש
            document.querySelectorAll('#login-otp-boxes .otp-box-digit').forEach(d => { d.disabled = false; });
            const vBtn = document.getElementById('login-verify-btn');
            if (vBtn) { vBtn.disabled = false; vBtn.innerText = 'Verify & Sign In'; }
            // איפוס תיבות הקוד והטיימר לחמש דקות
            clearLoginOtpBoxes();
            startLoginOtpCountdown();
            showMessage('New verification code sent to your email.', false);
        } else {
            showMessage(data.message || 'Unable to resend code.', true);
        }
    } catch (err) {
        showMessage('Connection error with ShadowNet server.', true);
    } finally {
        if (resendBtn) resendBtn.disabled = false;
    }
}

// חזרה לשלב הראשון של אימייל וסיסמה
function backToLoginStep1() {
    // עצירת טיימר הקוד
    if (loginOtpTimerInterval) clearInterval(loginOtpTimerInterval);
    // החלפת תצוגה חזרה לטופס הראשון
    document.getElementById('login-form-step2').style.display = 'none';
    document.getElementById('login-form-step1').style.display = 'block';
    // הסתרת הודעות ישנות
    const msgBox = document.getElementById('status-message');
    if (msgBox) msgBox.style.display = 'none';
}

// הפעלת שעון ספירה לאחור של חמש דקות
function startLoginOtpCountdown() {
    if (loginOtpTimerInterval) clearInterval(loginOtpTimerInterval);
    // אתחול לשלוש מאות שניות
    loginOtpTimerSeconds = 300;
    updateLoginOtpTimerDisplay();

    const timerBox = document.getElementById('login-otp-timer-box');
    if (timerBox) timerBox.className = 'otp-timer-box';

    loginOtpTimerInterval = setInterval(() => {
        // הפחתת שנייה אחת
        loginOtpTimerSeconds--;
        updateLoginOtpTimerDisplay();

        // הדגשת אזהרה בדקה האחרונה
        if (loginOtpTimerSeconds <= 60 && loginOtpTimerSeconds > 0 && timerBox) {
            timerBox.classList.add('timer-warning');
        }

        // עצירה כשנגמר הזמן
        if (loginOtpTimerSeconds <= 0) {
            clearInterval(loginOtpTimerInterval);
            loginOtpTimerInterval = null;
            if (timerBox) {
                timerBox.classList.remove('timer-warning');
                timerBox.classList.add('timer-expired');
            }
            showMessage('Verification code expired. Please click Resend code.', true);
        }
    }, 1000);
}

// עדכון תצוגת הדקות והשניות של הטיימר
function updateLoginOtpTimerDisplay() {
    const el = document.getElementById('login-otp-timer-countdown');
    if (!el) return;
    const mins = Math.floor(Math.max(0, loginOtpTimerSeconds) / 60);
    const secs = Math.max(0, loginOtpTimerSeconds) % 60;
    el.textContent = `${String(mins).padStart(2, '0')}:${String(secs).padStart(2, '0')}`;
}

// קריאת שש הספרות מתוך תיבות הקוד
function getLoginEnteredOtp() {
    const digits = document.querySelectorAll('#login-otp-boxes .otp-box-digit');
    let code = '';
    digits.forEach(d => { code += d.value.trim(); });
    return code;
}

// ניקוי כל תיבות הקוד
function clearLoginOtpBoxes() {
    const digits = document.querySelectorAll('#login-otp-boxes .otp-box-digit');
    digits.forEach(d => {
        d.value = '';
        d.classList.remove('filled');
    });
}

// הגדרת מעבר אוטומטי והדבקה של קוד בשש התיבות
(function setupLoginOtpInputs() {
    const digits = document.querySelectorAll('#login-otp-boxes .otp-box-digit');
    digits.forEach((input, idx) => {
        input.addEventListener('input', function () {
            // השארת ספרות בלבד
            const val = this.value.replace(/[^0-9]/g, '');
            this.value = val;
            if (val) {
                this.classList.add('filled');
                if (idx < digits.length - 1) digits[idx + 1].focus();
            } else {
                this.classList.remove('filled');
            }
        });

        input.addEventListener('keydown', function (e) {
            // חזרה אחורה במחיקה
            if (e.key === 'Backspace' && !this.value && idx > 0) {
                digits[idx - 1].focus();
                digits[idx - 1].value = '';
                digits[idx - 1].classList.remove('filled');
            }
        });

        input.addEventListener('paste', function (e) {
            // תמיכה בהדבקת קוד מלא של שש ספרות
            e.preventDefault();
            const pasted = (e.clipboardData || window.clipboardData).getData('text').replace(/[^0-9]/g, '');
            for (let i = 0; i < Math.min(pasted.length, digits.length); i++) {
                digits[i].value = pasted[i];
                digits[i].classList.add('filled');
            }
        });
    });
})();
