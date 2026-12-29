import { format, isValid, parseISO } from 'date-fns';

export const EMPTY_VALUE = '—';
export const NOT_APPLICABLE = 'n/a';

const decimalFormatters = new Map<number, Intl.NumberFormat>();

function getDecimalFormatter(fractionDigits: number): Intl.NumberFormat {
  let formatter = decimalFormatters.get(fractionDigits);
  if (!formatter) {
    formatter = new Intl.NumberFormat('bs-BA', {
      minimumFractionDigits: fractionDigits,
      maximumFractionDigits: fractionDigits
    });
    decimalFormatters.set(fractionDigits, formatter);
  }
  return formatter;
}

export function formatDate(value: string | Date | null | undefined): string {
  if (!value) return EMPTY_VALUE;
  const date = typeof value === 'string' ? parseISO(value) : value;
  return isValid(date) ? format(date, 'dd.MM.yyyy') : EMPTY_VALUE;
}

export function formatDateTime(value: string | Date | null | undefined): string {
  if (!value) return EMPTY_VALUE;
  const date = typeof value === 'string' ? parseISO(value) : value;
  return isValid(date) ? format(date, 'dd.MM.yyyy. HH:mm') : EMPTY_VALUE;
}

export function formatDecimal(value: number | null | undefined, fractionDigits = 2): string {
  if (value === null || value === undefined || Number.isNaN(value)) {
    return EMPTY_VALUE;
  }
  return getDecimalFormatter(fractionDigits).format(value);
}

export function formatPercent(value: number | null | undefined): string {
  if (value === null || value === undefined || Number.isNaN(value)) {
    return NOT_APPLICABLE;
  }
  return `${Math.round(value)} %`;
}
