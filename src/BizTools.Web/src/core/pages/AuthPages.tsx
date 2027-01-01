import { useState, type FormEvent } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { coreApi } from '../lib/api';
import { useAuth } from '../lib/auth';
import { Button, Card, CardHeader, Checkbox, EmptyState, Field, Input, Notice } from '../components/ui';

export function LoginPage() {
  const { setUser, sessionExpired } = useAuth();
  const navigate = useNavigate();

  const [mode, setMode] = useState<'login' | 'register'>('login');
  const [email, setEmail] = useState('');
  const [fullName, setFullName] = useState('');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [rememberMe, setRememberMe] = useState(false);
  const [busy, setBusy] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setErrorMsg(null);
    setBusy(true);
    try {
      const user =
        mode === 'login'
          ? await coreApi.login({ email, password, rememberMe })
          : await coreApi.register({ email, fullName, password });
      setUser(user);
      navigate(user.mustChangePassword ? '/promjena-lozinke' : '/app', { replace: true });
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : 'Prijava nije uspjela.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="flex min-h-screen items-center justify-center bg-ground p-4">
      <Card className="w-full max-w-sm">
        <div className="border-b border-rule px-5 py-4">
          <Link to="/" className="text-lg font-bold tracking-tight text-ink">
            BizTools OS
          </Link>
          <p className="mt-0.5 text-xs text-ink-soft">
            {mode === 'login' ? 'Prijava u radni prostor' : 'Kreiraj novi korisnički račun'}
          </p>
        </div>

        <form onSubmit={handleSubmit} data-enter-submit="true" className="space-y-4 px-5 py-5">
          {sessionExpired && (
            <Notice tone="warn">Sesija je istekla. Prijavite se ponovo da nastavite rad.</Notice>
          )}
          {errorMsg && <Notice tone="bad">{errorMsg}</Notice>}

          <div className="flex rounded border border-rule bg-surface-2 p-0.5 text-xs">
            <button
              type="button"
              onClick={() => {
                setMode('login');
                setErrorMsg(null);
              }}
              className={`flex-1 rounded py-1.5 font-medium ${mode === 'login' ? 'bg-surface text-ink' : 'text-ink-soft'}`}
            >
              Prijava
            </button>
            <button
              type="button"
              onClick={() => {
                setMode('register');
                setErrorMsg(null);
              }}
              className={`flex-1 rounded py-1.5 font-medium ${mode === 'register' ? 'bg-surface text-ink' : 'text-ink-soft'}`}
            >
              Kreiraj račun
            </button>
          </div>

          {mode === 'register' && (
            <Field label="Ime i prezime" required htmlFor="register-name">
              <Input
                id="register-name"
                value={fullName}
                onChange={(e) => setFullName(e.target.value)}
                required
                autoComplete="name"
              />
            </Field>
          )}

          <Field label="E-mail adresa" required htmlFor="login-email">
            <Input
              id="login-email"
              type="email"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              required
              autoComplete="email"
            />
          </Field>

          <Field
            label="Lozinka"
            required
            htmlFor="login-password"
            hint={mode === 'register' ? 'Najmanje 8 znakova, veliko, malo slovo i cifra.' : undefined}
          >
            <div className="flex gap-1.5">
              <Input
                id="login-password"
                type={showPassword ? 'text' : 'password'}
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                required
                autoComplete={mode === 'login' ? 'current-password' : 'new-password'}
              />
              <Button tabIndex={-1} variant="secondary" onClick={() => setShowPassword((v) => !v)}>
                {showPassword ? 'Sakrij' : 'Prikaži'}
              </Button>
            </div>
          </Field>

          {mode === 'login' && (
            <div className="flex items-center justify-between gap-2">
              <Checkbox label="Zapamti me" checked={rememberMe} onChange={setRememberMe} />
              <Link to="/reset-lozinke" className="text-xs font-medium text-accent hover:text-accent-ink">
                Zaboravljena lozinka?
              </Link>
            </div>
          )}

          <Button type="submit" variant="primary" className="w-full" disabled={busy}>
            {busy ? 'Obrađujem…' : mode === 'login' ? 'Prijavi se' : 'Kreiraj račun'}
          </Button>
        </form>
      </Card>
    </div>
  );
}

export function ChangePasswordPage() {
  const { user, setUser, logout } = useAuth();
  const navigate = useNavigate();

  const [currentPassword, setCurrentPassword] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [busy, setBusy] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setErrorMsg(null);
    if (newPassword !== confirmPassword) {
      setErrorMsg('Nova lozinka i potvrda se ne podudaraju.');
      return;
    }
    setBusy(true);
    try {
      const updated = await coreApi.changePassword({ currentPassword, newPassword });
      setUser(updated);
      navigate('/app', { replace: true });
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : 'Promjena lozinke nije uspjela.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="flex min-h-screen items-center justify-center bg-ground p-4">
      <Card className="w-full max-w-md">
        <CardHeader
          title="Obavezna promjena lozinke"
          description={user ? `Nalog: ${user.email}` : 'Postavite novu ličnu lozinku prije nastavka rada.'}
        />
        <form onSubmit={handleSubmit} className="space-y-4 p-4">
          {errorMsg && <Notice tone="bad">{errorMsg}</Notice>}

          <Field label="Trenutna lozinka" required>
            <Input
              type="password"
              value={currentPassword}
              onChange={(e) => setCurrentPassword(e.target.value)}
              required
            />
          </Field>
          <Field label="Nova lozinka" required hint="Najmanje 8 znakova, veliko, malo slovo i cifra.">
            <Input
              type="password"
              value={newPassword}
              onChange={(e) => setNewPassword(e.target.value)}
              required
            />
          </Field>
          <Field label="Potvrdi novu lozinku" required>
            <Input
              type="password"
              value={confirmPassword}
              onChange={(e) => setConfirmPassword(e.target.value)}
              required
            />
          </Field>

          <div className="flex items-center justify-between gap-2 pt-2">
            <Button
              variant="ghost"
              onClick={async () => {
                await logout();
                navigate('/prijava');
              }}
            >
              Odjava
            </Button>
            <Button type="submit" variant="primary" disabled={busy}>
              {busy ? 'Snimam…' : 'Sačuvaj lozinku'}
            </Button>
          </div>
        </form>
      </Card>
    </div>
  );
}

export function ResetPasswordPage() {
  const [params] = useSearchParams();
  const initialEmail = params.get('email') ?? '';
  const token = params.get('token') ?? '';

  const [email, setEmail] = useState(initialEmail);
  const [newPassword, setNewPassword] = useState('');
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

  const handleRequest = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setNotice(null);
    try {
      const res = await coreApi.forgotPassword(email);
      setNotice({ tone: 'good', text: res.message });
    } catch (err) {
      setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Slanje nije uspjelo.' });
    } finally {
      setBusy(false);
    }
  };

  const handleReset = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setNotice(null);
    try {
      await coreApi.resetPassword({ email, token, newPassword });
      setNotice({ tone: 'good', text: 'Lozinka je uspješno promijenjena. Sada se možete prijaviti.' });
    } catch (err) {
      setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Reset lozinke nije uspio.' });
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="flex min-h-screen items-center justify-center bg-ground p-4">
      <Card className="w-full max-w-sm">
        <CardHeader
          title={token ? 'Postavi novu lozinku' : 'Reset lozinke'}
          description={token ? 'Unesite novu lozinku za vaš nalog.' : 'Pošaljite link za reset lozinke na e-mail.'}
        />
        <form onSubmit={token ? handleReset : handleRequest} className="space-y-4 p-4">
          {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

          <Field label="E-mail adresa" required>
            <Input type="email" value={email} onChange={(e) => setEmail(e.target.value)} required />
          </Field>

          {token && (
            <Field label="Nova lozinka" required hint="Najmanje 8 znakova, veliko, malo slovo i cifra.">
              <Input
                type="password"
                value={newPassword}
                onChange={(e) => setNewPassword(e.target.value)}
                required
              />
            </Field>
          )}

          <Button type="submit" variant="primary" className="w-full" disabled={busy}>
            {busy ? 'Obrađujem…' : token ? 'Sačuvaj lozinku' : 'Pošalji uputstvo'}
          </Button>

          <div className="text-center">
            <Link to="/prijava" className="text-xs font-medium text-accent hover:text-accent-ink">
              Nazad na prijavu
            </Link>
          </div>
        </form>
      </Card>
    </div>
  );
}

export function UnlinkedAccountPage() {
  const { logout } = useAuth();
  const navigate = useNavigate();
  return (
    <div className="flex min-h-screen items-center justify-center bg-ground p-4">
      <Card className="w-full max-w-md">
        <EmptyState
          title="Nalog nije povezan sa profilom"
          description="Vaš nalog za prijavu postoji, ali još nije povezan sa korisničkim profilom u aplikaciji. Kontaktirajte administratora sistema."
          action={
            <Button
              variant="secondary"
              onClick={async () => {
                await logout();
                navigate('/prijava');
              }}
            >
              Odjava
            </Button>
          }
        />
      </Card>
    </div>
  );
}

export function ForbiddenPage() {
  return (
    <Card>
      <EmptyState
        title="Nemate pristup ovom ekranu"
        description="Vaš korisnički nalog nema potrebnu permisiju ili traženi modul nije aktiviran za odabranu firmu."
        action={
          <Link to="/app">
            <Button variant="secondary">Nazad na Komandnu tablu</Button>
          </Link>
        }
      />
    </Card>
  );
}

export function NotFoundPage() {
  return (
    <Card>
      <EmptyState
        title="Stranica ne postoji"
        description="Tražena adresa nije pronađena u BizTools OS radnom prostoru."
        action={
          <Link to="/app">
            <Button variant="secondary">Nazad na Komandnu tablu</Button>
          </Link>
        }
      />
    </Card>
  );
}
