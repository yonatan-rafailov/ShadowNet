// כתובת שרת ה-API
const API_BASE = (window.location.port === '5000') ? window.location.origin : 'http://localhost:5000';

let pendingRegEmail = ''; // האימייל שנמצא בתהליך הרשמה
let pendingRegCode  = ''; // הקוד שאומת בהצלחה

// הצגת הודעת סטטוס
function showMessage(text, isError) {
    // אלמנט תיבת ההודעה
    const msgEl = document.getElementById('status-message');
    // שתילת הטקסט של ההודעה
    msgEl.innerText = text;
    // הוספת צבע אדום לשגיאה או ירוק להצלחה
    msgEl.className = 'status-msg ' + (isError ? 'status-error' : 'status-success');
    // הצגת האלמנט על המסך
    msgEl.style.display = 'block';
}

// בדיקת תקינות אימייל בזמן אמת שלב 1
function liveValidateEmail(force = false) {
    // שדה קלט האימייל
    const el  = document.getElementById('signup-email');
    // אלמנט הודעת השגיאה מתחת לשדה
    const err = document.getElementById('email-error');
    // קריאת הערך הנקי ללא רווחים
    const val = el.value.trim();

    // אם השדה ריק
    if (!val) {
        // אם נדרש לבדוק בעת שליחה
        if (force) { setFieldError(el, err, 'Please enter your email address'); return false; }
        // ניקוי סימון שגיאה
        clearField(el, err); return true;
    }
    // בדיקה מול פונקציית האימות הראשית
    const check = isValidEmail(val);
    // אם המבנה אינו חוקי מציגים הודעת שגיאה
    if (!check.ok) { setFieldError(el, err, check.msg); return false; }
    // סימון השדה במסגרת ירוקה
    setFieldOk(el, err); return true;
}

// בדיקת תקינות שם מלא בזמן אמת שלב 3
function liveValidateFullName(force = false) {
    // שדה קלט השם המלא
    const el  = document.getElementById('full-name');
    // אלמנט הודעת השגיאה
    const err = document.getElementById('fullname-error');
    // קריאת הערך הנקי ללא רווחים
    const val = el.value.trim();

    // אם השדה ריק
    if (!val) {
        // דרישת מילוי השדה
        if (force) { setFieldError(el, err, 'Full name is required'); return false; }
        // ניקוי סימון שגיאה
        clearField(el, err); return true;
    }
    // בדיקת אורך מינימלי של 2 אותיות
    if (val.length < 2) { setFieldError(el, err, 'Name must be at least 2 characters'); return false; }
    // סימון השדה כתקין
    setFieldOk(el, err); return true;
}

// בדיקת תקינות שם משתמש בזמן אמת שלב 3
function liveValidateUsername(force = false) {
    // שדה קלט שם המשתמש
    const el  = document.getElementById('username');
    // אלמנט הודעת השגיאה
    const err = document.getElementById('username-error');
    // קריאת הערך הנקי
    const val = el.value.trim();

    // אם השדה ריק
    if (!val) {
        // דרישת מילוי השדה
        if (force) { setFieldError(el, err, 'Username is required'); return false; }
        // ניקוי סימון שגיאה
        clearField(el, err); return true;
    }
    // בדיקת אורך מינימלי של 3 תווים
    if (val.length < 3) { setFieldError(el, err, 'Username must be at least 3 characters'); return false; }
    // בדיקה שהכינוי מכיל אותיות מספרים ומקפים בלבד
    if (!/^[a-zA-Z0-9_.\-]+$/.test(val)) {
        setFieldError(el, err, 'Only letters, numbers, _ and . allowed'); return false;
    }
    // סימון השדה כתקין במסגרת ירוקה
    setFieldOk(el, err); return true;
}

// בדיקת תקינות סיסמה ועדכון סרגל חוזק בזמן אמת (שלב 3)
function liveValidatePassword(force = false) {
    const el   = document.getElementById('signup-password');
    const err  = document.getElementById('password-error');
    const wrap = document.getElementById('pass-strength-wrap');
    const fill = document.getElementById('pass-strength-fill');
    const hint = document.getElementById('pass-hint');
    const val  = el.value;

    if (!val) {
        wrap.style.display = 'none';
        if (force) { setFieldError(el, err, 'Password is required'); return false; }
        clearField(el, err); return true;
    }

    const check = validatePasswordRules(val);
    if (!check.ok) {
        wrap.style.display = 'none';
        setFieldError(el, err, check.msg);
        return false;
    }

    // עדכון סרגל חוזק
    wrap.style.display = 'block';
    fill.style.width      = (check.score / 5 * 100) + '%';
    fill.style.background = check.strength.color;
    hint.innerText        = check.strength.label;
    hint.style.color      = check.strength.color;

    setFieldOk(el, err);
    liveValidateConfirmPassword(); // עדכון שדה האימות אם הוקלד
    return true;
}

// בדיקת התאמת אישור סיסמה בזמן אמת (שלב 3)
function liveValidateConfirmPassword(force = false) {
    const el      = document.getElementById('signup-password-confirm');
    const err     = document.getElementById('confirm-password-error');
    const passVal = document.getElementById('signup-password').value;
    const val     = el.value;

    if (!val) {
        if (force) { setFieldError(el, err, 'Please confirm your password'); return false; }
        clearField(el, err); return true;
    }
    if (val !== passVal) { setFieldError(el, err, 'Passwords do not match'); return false; }
    setFieldOk(el, err); return true;
}

// שלב 1: שליחת קוד אימות לאימייל
async function handleInitialSignUp(event) {
    event.preventDefault();
    if (!liveValidateEmail(true)) return false;

    const email = document.getElementById('signup-email').value.trim();
    const btn   = document.getElementById('signup-submit-btn');
    btn.disabled = true;
    btn.innerText = 'Sending verification code...';

    try {
        const res  = await fetch(`${API_BASE}/api/auth/register-send-code`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ email })
        });
        const data = await res.json();

        if (res.ok && data.success) {
            pendingRegEmail = email;
            document.getElementById('reg-target-email-display').innerText = email;
            document.getElementById('signup-form-step1').style.display = 'none';
            document.getElementById('signup-form-step2').style.display = 'block';
            showMessage('✓ Verification code sent! Please enter the 6 digits.', false);
            setupRegOtpBoxes('reg-otp-boxes', () => document.getElementById('reg-otp-submit-btn').focus());
            startRegOtpCountdown();
        } else {
            showMessage('✗ ' + (data.message || 'Registration error'), true);
            btn.disabled = false;
            btn.innerText = 'Continue to Verification';
        }
    } catch (err) {
        showMessage('✗ Server connection error: ' + err.message, true);
        btn.disabled = false;
        btn.innerText = 'Continue to Verification';
    }
    return false;
}

// ניהול טיימר ספירה לאחור של 10 דקות עבור קוד האימות
// טיימר ספירה לאחור של חמש דקות עבור קוד האימות
let regOtpTimerSeconds  = 300;
let regOtpTimerInterval = null;

function startRegOtpCountdown() {
    if (regOtpTimerInterval) clearInterval(regOtpTimerInterval);
    // איפוס הטיימר לשלוש מאות שניות
    regOtpTimerSeconds = 300;
    updateRegOtpTimerDisplay();
    const box = document.getElementById('reg-otp-timer-box');
    if (box) box.className = 'otp-timer-box';
    setRegOtpInputsDisabled(false);

    regOtpTimerInterval = setInterval(() => {
        regOtpTimerSeconds--;
        updateRegOtpTimerDisplay();
        if (regOtpTimerSeconds <= 60 && regOtpTimerSeconds > 0 && box)
            box.classList.add('timer-warning');
        if (regOtpTimerSeconds <= 0) {
            clearInterval(regOtpTimerInterval);
            regOtpTimerInterval = null;
            if (box) { box.classList.remove('timer-warning'); box.classList.add('timer-expired'); }
            setRegOtpInputsDisabled(true);
            showMessage('⚠️ Code expired. Please click "Resend Code".', true);
        }
    }, 1000);
}

function updateRegOtpTimerDisplay() {
    const el = document.getElementById('reg-otp-timer-countdown');
    if (!el) return;
    const m = Math.floor(Math.max(0, regOtpTimerSeconds) / 60);
    const s = Math.max(0, regOtpTimerSeconds) % 60;
    el.innerText = `${String(m).padStart(2,'0')}:${String(s).padStart(2,'0')}`;
}

function setRegOtpInputsDisabled(disabled) {
    document.querySelectorAll('#reg-otp-boxes .otp-box-digit').forEach(d => d.disabled = disabled);
    const btn = document.getElementById('reg-otp-submit-btn');
    if (btn) btn.disabled = disabled;
}

// אתחול 6 קוביות הקוד (מעבר אוטומטי, מחיקה והדבקה)
function setupRegOtpBoxes(containerId, onComplete) {
    const container = document.getElementById(containerId);
    if (!container) return;
    const inputs = container.querySelectorAll('.otp-box-digit');

    inputs.forEach((inp, i) => {
        inp.value = '';
        inp.classList.remove('filled');
        inp.disabled = false;

        inp.oninput = () => {
            inp.value = inp.value.replace(/[^0-9]/g, '').slice(-1);
            inp.classList.toggle('filled', !!inp.value);
            if (inp.value && i < inputs.length - 1) inputs[i + 1].focus();
            if (getRegEnteredOtp(containerId).length === 6 && onComplete) onComplete();
        };
        inp.onkeydown = (e) => {
            if (e.key === 'Backspace') {
                if (!inp.value && i > 0) { inputs[i-1].value = ''; inputs[i-1].classList.remove('filled'); inputs[i-1].focus(); }
                else { inp.value = ''; inp.classList.remove('filled'); }
            } else if (e.key === 'ArrowLeft'  && i > 0)                inputs[i-1].focus();
              else if (e.key === 'ArrowRight' && i < inputs.length - 1) inputs[i+1].focus();
        };
        inp.onpaste = (e) => {
            e.preventDefault();
            const digits = (e.clipboardData || window.clipboardData).getData('text').replace(/[^0-9]/g, '');
            if (!digits) return;
            inputs.forEach((box, idx) => {
                box.value = idx < digits.length ? digits[idx] : '';
                box.classList.toggle('filled', !!box.value);
            });
            inputs[Math.min(digits.length, inputs.length - 1)].focus();
            if (getRegEnteredOtp(containerId).length === 6 && onComplete) onComplete();
        };
    });
    setTimeout(() => inputs[0].focus(), 100);
}

function getRegEnteredOtp(cid) {
    let code = '';
    document.querySelectorAll(`#${cid} .otp-box-digit`).forEach(i => code += i.value);
    return code;
}

// שלב 2: אימות קוד ה-OTP
async function handleVerifyRegisterOtp(event) {
    event.preventDefault();
    const code = getRegEnteredOtp('reg-otp-boxes');
    const btn  = document.getElementById('reg-otp-submit-btn');

    if (code.length !== 6) { showMessage('Please enter all 6 digits', true); return false; }
    if (regOtpTimerSeconds <= 0) { showMessage('⚠️ Code expired. Click "Resend Code".', true); return false; }

    btn.disabled = true;
    btn.innerText = 'Verifying...';

    try {
        const res  = await fetch(`${API_BASE}/api/auth/verify-register-code`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ email: pendingRegEmail, code })
        });
        const data = await res.json();

        if (res.ok && data.success) {
            pendingRegCode = code;
            if (regOtpTimerInterval) clearInterval(regOtpTimerInterval);
            document.getElementById('signup-form-step2').style.display = 'none';
            document.getElementById('signup-form-step3').style.display = 'block';
            showMessage('✓ Email verified! Please fill in your account details.', false);
            document.getElementById('full-name').focus();
        } else {
            showMessage('✗ ' + (data.message || 'Incorrect or expired code'), true);
            btn.disabled = false;
            btn.innerText = 'Verify Code';
        }
    } catch (err) {
        showMessage('✗ Server error: ' + err.message, true);
        btn.disabled = false;
        btn.innerText = 'Verify Code';
    }
    return false;
}

// שלב 3: סיום ההרשמה ושמירת המשתמש
async function handleCompleteRegistration(event) {
    event.preventDefault();

    const fnOk  = liveValidateFullName(true);
    const unOk  = liveValidateUsername(true);
    const pwOk  = liveValidatePassword(true);
    const cpOk  = liveValidateConfirmPassword(true);
    // בדיקה שהמשתמש סימן את תיבת האישור למדיניות הפרטיות
    const privacyBox = document.getElementById('reg-privacy-checkbox');
    // שליפת אלמנט הודעת השגיאה של הפרטיות
    const privacyErr = document.getElementById('privacy-error');
    // שמירת תוצאת הבדיקה
    const privacyOk = privacyBox && privacyBox.checked;
    // אם התיבה לא סומנה מציגים הודעה אדומה מתחתיה
    if (!privacyOk && privacyErr) {
        // הצגת הודעת חובה ברורה באנגלית
        privacyErr.textContent = 'Please agree to the Privacy Policy to continue';
    } else if (privacyErr) {
        // ניקוי הודעת השגיאה אם סומנה
        privacyErr.textContent = '';
    }
    if (!fnOk || !unOk || !pwOk || !cpOk || !privacyOk) {
        showMessage('Please fix the errors highlighted above', true);
        return false;
    }

    const btn = document.getElementById('reg-complete-btn');
    btn.disabled = true;
    btn.innerText = 'Creating account...';

    try {
        const res  = await fetch(`${API_BASE}/api/auth/register-complete`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                email:    pendingRegEmail,
                code:     pendingRegCode,
                fullName: document.getElementById('full-name').value.trim(),
                username: document.getElementById('username').value.trim(),
                password: document.getElementById('signup-password').value
            })
        });
        const data = await res.json();

        if (res.ok && data.success) {
            showMessage('✓ Account created successfully!', false);
            setTimeout(() => {
                window.location.href = 'login.html?registered=true&email=' + encodeURIComponent(pendingRegEmail);
            }, 1200);
        } else {
            showMessage('✗ ' + (data.message || 'Account creation failed'), true);
            btn.disabled = false;
            btn.innerText = 'Create Account';
        }
    } catch (err) {
        showMessage('✗ Server error: ' + err.message, true);
        btn.disabled = false;
        btn.innerText = 'Create Account';
    }
    return false;
}

// חזרה לשלב 1 (שינוי אימייל)
function backToRegStep1() {
    if (regOtpTimerInterval) clearInterval(regOtpTimerInterval);
    document.getElementById('signup-form-step2').style.display = 'none';
    document.getElementById('signup-form-step1').style.display = 'block';
    const btn = document.getElementById('signup-submit-btn');
    btn.disabled = false;
    btn.innerText = 'Continue to Verification';
    document.getElementById('status-message').style.display = 'none';
}

// שליחת קוד חוזרת
async function resendRegisterOtpCode() {
    const btn = document.getElementById('reg-resend-code-btn');
    btn.disabled = true;
    btn.innerText = 'Sending...';
    try {
        const res  = await fetch(`${API_BASE}/api/auth/resend-code`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ email: pendingRegEmail, purpose: 'register' })
        });
        const data = await res.json();
        if (res.ok && data.success) {
            showMessage('✓ New verification code sent successfully!', false);
            setupRegOtpBoxes('reg-otp-boxes');
            startRegOtpCountdown();
        } else {
            showMessage('✗ ' + (data.message || 'Failed to resend code'), true);
        }
    } catch (err) {
        showMessage('✗ Connection error: ' + err.message, true);
    }
    setTimeout(() => { btn.disabled = false; btn.innerText = 'Resend Code'; }, 5000);
}
