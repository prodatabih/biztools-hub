import {
  useEffect,
  useRef,
  useState,
  type ButtonHTMLAttributes,
  type InputHTMLAttributes,
  type ReactNode,
  type SelectHTMLAttributes,
  type TextareaHTMLAttributes
} from 'react';
import { ApiError } from '../lib/api';

// --- Button ---

export type ButtonVariant = 'primary' | 'secondary' | 'ghost' | 'danger';

const BUTTON_STYLES: Record<ButtonVariant, string> = {
  primary: 'bg-accent text-on-accent hover:bg-accent-ink border border-transparent',
  secondary: 'bg-surface text-ink border border-rule-strong hover:bg-surface-2',
  ghost: 'bg-transparent text-ink-soft border border-transparent hover:bg-surface-2 hover:text-ink',
  danger: 'bg-bad text-on-bad border border-transparent hover:opacity-90'
};

export interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: ButtonVariant;
}

export function Button({ variant = 'secondary', className = '', type = 'button', ...props }: ButtonProps) {
  return (
    <button
      type={type}
      data-primary-action={variant === 'primary' || variant === 'danger' ? 'true' : undefined}
      className={`inline-flex items-center justify-center gap-1.5 rounded px-3 py-1.5 text-sm font-medium transition-colors disabled:opacity-50 disabled:cursor-not-allowed ${BUTTON_STYLES[variant]} ${className}`}
      {...props}
    />
  );
}

// --- Field, Input, Select, Textarea, Checkbox ---

export function Field({
  label,
  hint,
  error,
  required,
  htmlFor,
  children,
  className = ''
}: {
  label: string;
  hint?: string;
  error?: string | null;
  required?: boolean;
  htmlFor?: string;
  children: ReactNode;
  className?: string;
}) {
  return (
    <div className={`space-y-1 ${className}`}>
      <label htmlFor={htmlFor} className="block text-sm font-medium text-ink">
        {label}
        {required && <span className="ml-0.5 text-bad">*</span>}
      </label>
      {children}
      {error ? (
        <p className="text-xs text-bad" role="alert">
          {error}
        </p>
      ) : hint ? (
        <p className="text-xs text-ink-faint">{hint}</p>
      ) : null}
    </div>
  );
}

export function Input({ className = '', ...props }: InputHTMLAttributes<HTMLInputElement>) {
  return (
    <input
      className={`w-full rounded border border-rule bg-surface px-2.5 py-1.5 text-sm text-ink placeholder:text-ink-faint disabled:bg-surface-2 disabled:text-ink-soft ${className}`}
      {...props}
    />
  );
}

export function Select({ className = '', ...props }: SelectHTMLAttributes<HTMLSelectElement>) {
  return (
    <select
      className={`w-full rounded border border-rule bg-surface px-2.5 py-1.5 text-sm text-ink disabled:bg-surface-2 disabled:text-ink-soft ${className}`}
      {...props}
    />
  );
}

export function Textarea({ className = '', ...props }: TextareaHTMLAttributes<HTMLTextAreaElement>) {
  return (
    <textarea
      className={`w-full rounded border border-rule bg-surface px-2.5 py-1.5 text-sm text-ink placeholder:text-ink-faint disabled:bg-surface-2 disabled:text-ink-soft ${className}`}
      {...props}
    />
  );
}

export function Checkbox({
  label,
  checked,
  onChange,
  disabled,
  className = ''
}: {
  label: string;
  checked: boolean;
  onChange: (checked: boolean) => void;
  disabled?: boolean;
  className?: string;
}) {
  return (
    <label className={`inline-flex items-center gap-2 text-sm text-ink-soft select-none ${disabled ? 'opacity-50' : 'cursor-pointer'} ${className}`}>
      <input
        type="checkbox"
        checked={checked}
        disabled={disabled}
        onChange={(e) => onChange(e.target.checked)}
        className="h-4 w-4 rounded border-rule accent-accent"
      />
      <span>{label}</span>
    </label>
  );
}

// --- Badge & Notice ---

export type SemanticTone = 'neutral' | 'accent' | 'good' | 'warn' | 'bad';

const TONE_STYLES: Record<SemanticTone, string> = {
  neutral: 'bg-surface-2 text-ink-soft border-rule',
  accent: 'bg-accent-wash text-accent-ink border-accent',
  good: 'bg-good-wash text-good border-good',
  warn: 'bg-warn-wash text-warn border-warn',
  bad: 'bg-bad-wash text-bad border-bad'
};

export function Badge({ tone = 'neutral', children, className = '' }: { tone?: SemanticTone; children: ReactNode; className?: string }) {
  return (
    <span className={`inline-flex items-center gap-1 rounded border px-1.5 py-0.5 text-xs font-medium ${TONE_STYLES[tone]} ${className}`}>
      {children}
    </span>
  );
}

export function Notice({
  tone = 'neutral',
  title,
  children,
  className = ''
}: {
  tone?: SemanticTone;
  title?: string;
  children: ReactNode;
  className?: string;
}) {
  const role = tone === 'bad' ? 'alert' : 'status';
  return (
    <div role={role} className={`rounded border px-3 py-2 text-sm ${TONE_STYLES[tone]} ${className}`}>
      {title && <div className="font-semibold">{title}</div>}
      <div>{children}</div>
    </div>
  );
}

// --- Card, CardHeader, Toolbar, Table ---

export function Card({ children, className = '' }: { children: ReactNode; className?: string }) {
  return <section className={`rounded border border-rule bg-surface ${className}`}>{children}</section>;
}

export function CardHeader({
  title,
  description,
  actions
}: {
  title: string;
  description?: string;
  actions?: ReactNode;
}) {
  return (
    <div className="flex flex-wrap items-start justify-between gap-3 border-b border-rule px-4 py-3">
      <div className="min-w-0">
        <h2 className="text-base font-semibold text-ink">{title}</h2>
        {description && <p className="mt-0.5 text-sm text-ink-soft">{description}</p>}
      </div>
      {actions && <div className="flex shrink-0 flex-wrap items-center gap-2">{actions}</div>}
    </div>
  );
}

export function Toolbar({ children, className = '' }: { children: ReactNode; className?: string }) {
  return (
    <div className={`flex flex-wrap items-end justify-between gap-3 border-b border-rule px-4 py-3 ${className}`}>
      {children}
    </div>
  );
}

export function Table({ children, className = '' }: { children: ReactNode; className?: string }) {
  return (
    <div className="w-full overflow-x-auto">
      <table className={`w-full border-collapse text-left text-sm ${className}`}>{children}</table>
    </div>
  );
}

export function Th({
  children,
  align = 'left',
  numeric = false,
  className = ''
}: {
  children?: ReactNode;
  align?: 'left' | 'right';
  numeric?: boolean;
  className?: string;
}) {
  return (
    <th
      className={`border-b border-rule-strong px-3 py-2 text-xs font-semibold text-ink-soft whitespace-nowrap ${align === 'right' || numeric ? 'text-right' : 'text-left'} ${className}`}
    >
      {children}
    </th>
  );
}

export function Td({
  children,
  align = 'left',
  numeric = false,
  colSpan,
  className = ''
}: {
  children?: ReactNode;
  align?: 'left' | 'right';
  numeric?: boolean;
  colSpan?: number;
  className?: string;
}) {
  return (
    <td
      colSpan={colSpan}
      className={`border-b border-rule px-3 py-2 text-sm text-ink ${align === 'right' || numeric ? 'text-right tabular whitespace-nowrap' : 'text-left'} ${className}`}
    >
      {children}
    </td>
  );
}

export function Tr({
  children,
  clickable,
  onClick,
  className = ''
}: {
  children: ReactNode;
  clickable?: boolean;
  onClick?: () => void;
  className?: string;
}) {
  return (
    <tr
      onClick={onClick}
      className={`${clickable || onClick ? 'cursor-pointer hover:bg-surface-2' : ''} ${className}`}
    >
      {children}
    </tr>
  );
}

// --- Screen States: Spinner, EmptyState, ErrorNotice ---

export function Spinner({ label = 'Učitavanje…' }: { label?: string }) {
  return (
    <div className="flex items-center justify-center gap-2.5 px-4 py-10 text-sm text-ink-soft" role="status">
      <span className="h-4 w-4 animate-spin rounded-full border-2 border-rule-strong border-t-accent" />
      <span>{label}</span>
    </div>
  );
}

export function EmptyState({
  title,
  description,
  action
}: {
  title: string;
  description: string;
  action?: ReactNode;
}) {
  return (
    <div className="flex flex-col items-center justify-center px-4 py-10 text-center">
      <h3 className="text-base font-semibold text-ink">{title}</h3>
      <p className="mt-1 max-w-md text-sm text-ink-soft">{description}</p>
      {action && <div className="mt-4">{action}</div>}
    </div>
  );
}

export function ErrorNotice({
  error,
  title = 'Greška pri obradi zahtjeva',
  onRetry
}: {
  error: unknown;
  title?: string;
  onRetry?: () => void;
}) {
  const apiErr = error instanceof ApiError ? error : null;
  const message =
    apiErr?.message ?? (error instanceof Error ? error.message : 'Došlo je do greške pri učitavanju podataka.');
  const correlationId = apiErr?.correlationId;

  return (
    <div role="alert" className="rounded border border-bad bg-bad-wash p-4 text-sm text-bad">
      <div className="font-semibold">{title}</div>
      <p className="mt-1">{message}</p>
      {correlationId && (
        <p className="mt-1 font-mono text-xs">Oznaka zahtjeva: {correlationId}</p>
      )}
      {onRetry && (
        <div className="mt-3">
          <Button variant="secondary" onClick={onRetry}>
            Pokušaj ponovo
          </Button>
        </div>
      )}
    </div>
  );
}

// --- Modal, ConfirmDialog, ReasonDialog ---

export function Modal({
  open,
  title,
  description,
  size = 'md',
  wide = false,
  onClose,
  footer,
  children
}: {
  open: boolean;
  title: string;
  description?: string;
  size?: 'md' | 'lg';
  wide?: boolean;
  onClose: () => void;
  footer?: ReactNode;
  children: ReactNode;
}) {
  const bodyRef = useRef<HTMLDivElement>(null);
  const onCloseRef = useRef(onClose);
  onCloseRef.current = onClose;

  useEffect(() => {
    if (!open) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onCloseRef.current();
    };
    window.addEventListener('keydown', onKeyDown);

    const firstInput = bodyRef.current?.querySelector<HTMLElement>('input, select, textarea');
    firstInput?.focus();

    return () => window.removeEventListener('keydown', onKeyDown);
  }, [open]);

  if (!open) return null;

  return (
    // Klik izvan dijaloga NE zatvara dijalog (skill-neapp §2.6)
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-scrim p-4">
      <div
        role="dialog"
        aria-modal="true"
        aria-label={title}
        className={`flex max-h-[90vh] w-full flex-col rounded border border-rule bg-surface ${size === 'lg' || wide ? 'max-w-3xl' : 'max-w-lg'}`}
      >
        <div className="flex items-start justify-between gap-3 border-b border-rule px-4 py-3">
          <div>
            <h3 className="text-base font-semibold text-ink">{title}</h3>
            {description && <p className="mt-0.5 text-xs text-ink-soft">{description}</p>}
          </div>
          <Button variant="ghost" onClick={onClose} aria-label="Zatvori dijalog" title="Zatvori (Esc)">
            ✕
          </Button>
        </div>

        <div ref={bodyRef} className="flex-1 overflow-y-auto px-4 py-4">
          {children}
        </div>

        {footer && (
          <div className="flex items-center justify-end gap-2 border-t border-rule px-4 py-3">
            {footer}
          </div>
        )}
      </div>
    </div>
  );
}

export function ConfirmDialog({
  open,
  title,
  message,
  confirmLabel,
  busy = false,
  onConfirm,
  onCancel
}: {
  open: boolean;
  title: string;
  message: string;
  confirmLabel: string;
  busy?: boolean;
  onConfirm: () => void;
  onCancel: () => void;
}) {
  return (
    <Modal
      open={open}
      title={title}
      onClose={onCancel}
      footer={
        <>
          <Button variant="secondary" onClick={onCancel} disabled={busy}>
            Odustani
          </Button>
          <Button variant="danger" onClick={onConfirm} disabled={busy}>
            {busy ? 'Izvršavam…' : confirmLabel}
          </Button>
        </>
      }
    >
      <p className="text-sm text-ink">{message}</p>
    </Modal>
  );
}

export function ReasonDialog({
  open,
  title,
  message,
  confirmLabel,
  busy = false,
  onConfirm,
  onCancel
}: {
  open: boolean;
  title: string;
  message: string;
  confirmLabel: string;
  busy?: boolean;
  onConfirm: (reason: string) => void;
  onCancel: () => void;
}) {
  const [reason, setReason] = useState('');
  const trimmed = reason.trim();
  const isValid = trimmed.length >= 5;

  useEffect(() => {
    if (open) setReason('');
  }, [open]);

  return (
    <Modal
      open={open}
      title={title}
      onClose={onCancel}
      footer={
        <>
          <Button variant="secondary" onClick={onCancel} disabled={busy}>
            Odustani
          </Button>
          <Button variant="primary" onClick={() => onConfirm(trimmed)} disabled={!isValid || busy}>
            {busy ? 'Snimam…' : confirmLabel}
          </Button>
        </>
      }
    >
      <div className="space-y-3">
        <p className="text-sm text-ink-soft">{message}</p>
        <Field
          label="Obrazloženje (upisuje se u revizijski log)"
          required
          hint="Najmanje 5 znakova."
          error={reason.length > 0 && !isValid ? 'Unesite najmanje 5 znakova obrazloženja.' : undefined}
        >
          <Textarea
            rows={3}
            value={reason}
            onChange={(e) => setReason(e.target.value)}
            placeholder="Navedite razlog izmjene…"
          />
        </Field>
      </div>
    </Modal>
  );
}
