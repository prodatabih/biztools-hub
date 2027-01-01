import { useEffect, useLayoutEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react';
import { createPortal } from 'react-dom';
import { useQuery } from '@tanstack/react-query';
import {
  addDays,
  addMonths,
  endOfMonth,
  endOfWeek,
  format,
  isSameDay,
  isSameMonth,
  isValid,
  parseISO,
  startOfMonth,
  startOfWeek,
  subMonths
} from 'date-fns';
import { coreApi } from '../lib/api';

const WEEKDAYS = ['Po', 'Ut', 'Sr', 'Če', 'Pe', 'Su', 'Ne'];
const MONTHS = [
  'Januar', 'Februar', 'Mart', 'April', 'Maj', 'Juni',
  'Juli', 'August', 'Septembar', 'Oktobar', 'Novembar', 'Decembar'
];
const YEARS = Array.from({ length: 61 }, (_, i) => 1995 + i);

function parseUserDate(raw: string): Date | null {
  const s = raw.trim();
  if (!s) return null;

  // ISO yyyy-MM-dd
  if (/^\d{4}-\d{2}-\d{2}$/.test(s)) {
    const d = parseISO(s);
    return isValid(d) ? d : null;
  }

  // Kompaktan 8-cifreni format ddMMyyyy
  if (/^\d{8}$/.test(s)) {
    const day = Number(s.slice(0, 2));
    const month = Number(s.slice(2, 4));
    const year = Number(s.slice(4, 8));
    return makeValidDate(year, month, day);
  }

  // dd.MM.yyyy ili d.M.yy
  const match = s.match(/^(\d{1,2})[./-](\d{1,2})[./-](\d{2,4})\.?$/);
  if (match) {
    const day = Number(match[1]);
    const month = Number(match[2]);
    let year = Number(match[3]);
    if (year < 100) year += year >= 70 ? 1900 : 2000;
    return makeValidDate(year, month, day);
  }

  return null;
}

function makeValidDate(year: number, month: number, day: number): Date | null {
  if (month < 1 || month > 12 || day < 1 || day > 31 || year < 1900 || year > 2100) return null;
  const d = new Date(year, month - 1, day);
  if (d.getFullYear() !== year || d.getMonth() !== month - 1 || d.getDate() !== day) return null;
  return d;
}

function toIso(date: Date): string {
  return format(date, 'yyyy-MM-dd');
}

function toDisplay(date: Date): string {
  return format(date, 'dd.MM.yyyy');
}

export interface DateInputProps {
  id?: string;
  value: string | null; // ISO yyyy-MM-dd ili prazan/null
  onChange: (isoDate: string) => void;
  placeholder?: string;
  disabled?: boolean;
  className?: string;
}

/**
 * Centralno polje za datum (dd.mm.gggg) sa vlastitim kalendarom i BiH praznicima.
 * Nikada ne koristi nativni HTML date input (skill-neapp §2.6).
 */
export function DateInput({
  id,
  value,
  onChange,
  placeholder = 'dd.mm.gggg',
  disabled = false,
  className = ''
}: DateInputProps) {
  const parsedValue = useMemo(() => (value ? parseUserDate(value) : null), [value]);
  const [text, setText] = useState(() => (parsedValue ? toDisplay(parsedValue) : ''));
  const [open, setOpen] = useState(false);
  const [viewMonth, setViewMonth] = useState<Date>(() => parsedValue ?? new Date());
  const [focusedDate, setFocusedDate] = useState<Date>(() => parsedValue ?? new Date());
  const [popupPos, setPopupPos] = useState<{ top: number; left: number; ready: boolean }>({ top: 0, left: 0, ready: false });

  const containerRef = useRef<HTMLDivElement>(null);
  const popupRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    setText(parsedValue ? toDisplay(parsedValue) : '');
    if (parsedValue) {
      setViewMonth(parsedValue);
      setFocusedDate(parsedValue);
    }
  }, [parsedValue]);

  const year = viewMonth.getFullYear();
  const holidaysQuery = useQuery({
    queryKey: ['public', 'holidays', year],
    queryFn: () => coreApi.publicHolidays(year),
    staleTime: 1000 * 60 * 60,
    enabled: open
  });

  const holidayMap = useMemo(() => {
    const map = new Map<string, string>();
    for (const h of holidaysQuery.data ?? []) {
      map.set(h.date, h.name);
    }
    return map;
  }, [holidaysQuery.data]);

  const updatePosition = () => {
    const rect = containerRef.current?.getBoundingClientRect();
    if (!rect) return;
    const popupRect = popupRef.current?.getBoundingClientRect();
    const popupHeight = popupRect?.height || 336;
    const popupWidth = popupRect?.width || 288;
    const margin = 8;

    const spaceBelow = window.innerHeight - rect.bottom - margin;
    const spaceAbove = rect.top - margin;

    let top: number;
    if (spaceBelow >= popupHeight + 4) {
      top = rect.bottom + 4;
    } else if (spaceAbove >= popupHeight + 4 || spaceAbove > spaceBelow) {
      top = Math.max(margin, rect.top - popupHeight - 4);
    } else {
      top = Math.max(margin, window.innerHeight - popupHeight - margin);
    }

    const left = Math.max(margin, Math.min(rect.left, window.innerWidth - popupWidth - margin));
    setPopupPos({ top, left, ready: true });
  };

  useLayoutEffect(() => {
    if (!open) {
      setPopupPos((prev) => (prev.ready ? { ...prev, ready: false } : prev));
      return;
    }
    updatePosition();
  }, [open, viewMonth]);

  useEffect(() => {
    if (!open) return;

    const onMouseDown = (e: MouseEvent) => {
      const target = e.target as Node;
      if (!containerRef.current?.contains(target) && !popupRef.current?.contains(target)) {
        setOpen(false);
      }
    };
    window.addEventListener('resize', updatePosition);
    window.addEventListener('scroll', updatePosition, true);
    document.addEventListener('mousedown', onMouseDown);
    return () => {
      window.removeEventListener('resize', updatePosition);
      window.removeEventListener('scroll', updatePosition, true);
      document.removeEventListener('mousedown', onMouseDown);
    };
  }, [open]);

  const selectDate = (d: Date) => {
    setText(toDisplay(d));
    onChange(toIso(d));
    setViewMonth(d);
    setFocusedDate(d);
    setOpen(false);
  };

  const handleBlur = () => {
    if (!text.trim()) {
      onChange('');
      return;
    }
    const d = parseUserDate(text);
    if (d) {
      setText(toDisplay(d));
      onChange(toIso(d));
    } else {
      // Neispravan unos briše vrijednost umjesto da zadrži staru koja se ne vidi
      setText('');
      onChange('');
    }
  };

  const handleCalendarKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    if (e.key === 'Escape') {
      e.preventDefault();
      setOpen(false);
      return;
    }
    if (e.key === 'Enter') {
      e.preventDefault();
      selectDate(focusedDate);
      return;
    }
    let next: Date | null = null;
    if (e.key === 'ArrowRight') next = addDays(focusedDate, 1);
    else if (e.key === 'ArrowLeft') next = addDays(focusedDate, -1);
    else if (e.key === 'ArrowDown') next = addDays(focusedDate, 7);
    else if (e.key === 'ArrowUp') next = addDays(focusedDate, -7);
    else if (e.key === 'PageDown') next = addMonths(focusedDate, 1);
    else if (e.key === 'PageUp') next = subMonths(focusedDate, 1);

    if (next) {
      e.preventDefault();
      setFocusedDate(next);
      setViewMonth(next);
    }
  };

  const calendarDays = useMemo(() => {
    const start = startOfWeek(startOfMonth(viewMonth), { weekStartsOn: 1 });
    const end = endOfWeek(endOfMonth(viewMonth), { weekStartsOn: 1 });
    const days: Date[] = [];
    let cur = start;
    while (cur <= end) {
      days.push(cur);
      cur = addDays(cur, 1);
    }
    return days;
  }, [viewMonth]);

  const today = new Date();

  return (
    <div ref={containerRef} className={`relative flex items-center ${className}`}>
      <input
        id={id}
        type="text"
        inputMode="numeric"
        value={text}
        disabled={disabled}
        placeholder={placeholder}
        onChange={(e) => setText(e.target.value)}
        onBlur={handleBlur}
        onKeyDown={(e) => {
          if (e.key === 'Enter') handleBlur();
          if (e.key === 'ArrowDown' && !open) setOpen(true);
        }}
        className="w-full rounded-l border border-rule bg-surface px-2.5 py-1.5 text-sm text-ink tabular placeholder:text-ink-faint disabled:bg-surface-2"
      />
      <button
        type="button"
        tabIndex={-1}
        disabled={disabled}
        onClick={() => setOpen((prev) => !prev)}
        aria-label="Otvori kalendar"
        title="Izaberi datum iz kalendara"
        className="rounded-r border border-l-0 border-rule bg-surface-2 px-2.5 py-1.5 text-sm text-ink-soft hover:text-ink disabled:opacity-50"
      >
        📅
      </button>

      {open &&
        createPortal(
          <div
            ref={popupRef}
            tabIndex={-1}
            onKeyDown={handleCalendarKeyDown}
            style={{
              position: 'fixed',
              top: popupPos.top,
              left: popupPos.left,
              visibility: popupPos.ready ? 'visible' : 'hidden'
            }}
            className="z-50 w-72 rounded border border-rule-strong bg-surface p-3 shadow-md"
          >
            <div className="mb-2 flex items-center justify-between gap-1">
              <button
                type="button"
                onClick={() => setViewMonth((m) => subMonths(m, 1))}
                aria-label="Prethodni mjesec"
                className="rounded px-2 py-1 text-xs font-medium text-ink-soft hover:bg-surface-2 hover:text-ink"
              >
                ‹
              </button>
              <div className="flex items-center gap-1">
                <select
                  aria-label="Mjesec"
                  value={viewMonth.getMonth()}
                  onChange={(e) => setViewMonth(new Date(viewMonth.getFullYear(), Number(e.target.value), 1))}
                  className="rounded border border-rule bg-surface px-1.5 py-0.5 text-xs font-semibold text-ink"
                >
                  {MONTHS.map((mName, idx) => (
                    <option key={mName} value={idx}>
                      {mName}
                    </option>
                  ))}
                </select>
                <select
                  aria-label="Godina"
                  value={viewMonth.getFullYear()}
                  onChange={(e) => setViewMonth(new Date(Number(e.target.value), viewMonth.getMonth(), 1))}
                  className="rounded border border-rule bg-surface px-1.5 py-0.5 text-xs font-semibold text-ink tabular"
                >
                  {YEARS.map((y) => (
                    <option key={y} value={y}>
                      {y}
                    </option>
                  ))}
                </select>
              </div>
              <button
                type="button"
                onClick={() => setViewMonth((m) => addMonths(m, 1))}
                aria-label="Sljedeći mjesec"
                className="rounded px-2 py-1 text-xs font-medium text-ink-soft hover:bg-surface-2 hover:text-ink"
              >
                ›
              </button>
            </div>

            <div className="mb-1 grid grid-cols-7 text-center text-[11px] font-semibold text-ink-faint">
              {WEEKDAYS.map((w) => (
                <div key={w} className="py-1">
                  {w}
                </div>
              ))}
            </div>

            <div className="grid grid-cols-7 gap-0.5 text-center text-xs">
              {calendarDays.map((day) => {
                const iso = toIso(day);
                const inMonth = isSameMonth(day, viewMonth);
                const selected = parsedValue ? isSameDay(day, parsedValue) : false;
                const isToday = isSameDay(day, today);
                const dayOfWeek = day.getDay();
                const isWeekend = dayOfWeek === 0 || dayOfWeek === 6;
                const holidayName = holidayMap.get(iso);

                return (
                  <button
                    key={iso}
                    type="button"
                    title={holidayName ?? undefined}
                    onClick={() => selectDate(day)}
                    className={`relative flex flex-col items-center justify-center rounded py-1.5 tabular ${
                      selected
                        ? 'bg-accent font-semibold text-on-accent'
                        : holidayName
                          ? 'bg-warn-wash text-warn hover:bg-accent-wash'
                          : isWeekend
                            ? 'bg-surface-2 text-ink-soft hover:bg-accent-wash'
                            : 'text-ink hover:bg-surface-2'
                    } ${!inMonth && !selected ? 'opacity-40' : ''} ${isToday && !selected ? 'ring-1 ring-accent' : ''}`}
                  >
                    <span>{day.getDate()}</span>
                    {holidayName && (
                      <span
                        className={`mt-0.5 h-1 w-1 rounded-full ${selected ? 'bg-on-accent' : 'bg-warn'}`}
                        aria-hidden="true"
                      />
                    )}
                  </button>
                );
              })}
            </div>

            <div className="mt-2.5 flex items-center justify-between border-t border-rule pt-2 text-xs">
              <div className="flex items-center gap-1">
                <button
                  type="button"
                  onClick={() => selectDate(today)}
                  className="rounded border border-rule bg-surface-2 px-2 py-1 text-ink hover:bg-accent-wash"
                >
                  danas
                </button>
                <button
                  type="button"
                  onClick={() => selectDate(addDays(parsedValue ?? today, 1))}
                  className="rounded border border-rule bg-surface-2 px-2 py-1 text-ink hover:bg-accent-wash"
                >
                  +1 d
                </button>
                <button
                  type="button"
                  onClick={() => selectDate(addDays(parsedValue ?? today, 7))}
                  className="rounded border border-rule bg-surface-2 px-2 py-1 text-ink hover:bg-accent-wash"
                >
                  +7 d
                </button>
              </div>
              <button
                type="button"
                onClick={() => {
                  setText('');
                  onChange('');
                  setOpen(false);
                }}
                className="text-ink-soft hover:text-ink"
              >
                Očisti
              </button>
            </div>
          </div>,
          document.body
        )}
    </div>
  );
}
