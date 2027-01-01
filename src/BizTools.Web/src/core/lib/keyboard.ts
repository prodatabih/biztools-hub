import { useEffect } from 'react';

const NON_NAVIGABLE_INPUT_TYPES = new Set([
  'submit',
  'button',
  'reset',
  'file',
  'hidden',
  'image',
  'search'
]);

const SELECTABLE_INPUT_TYPES = new Set([
  'text',
  'number',
  'email',
  'tel',
  'url',
  'password'
]);

const FIELD_SELECTOR = [
  'input:not([type="hidden"]):not([type="button"]):not([type="submit"]):not([type="reset"]):not([type="file"]):not([type="image"]):not([type="search"]):not([disabled]):not([readonly]):not([tabindex="-1"]):not([data-enter-skip="true"])',
  'select:not([disabled]):not([tabindex="-1"]):not([data-enter-skip="true"])',
  'textarea:not([disabled]):not([readonly]):not([tabindex="-1"]):not([data-enter-skip="true"])'
].join(', ');

function isVisible(el: HTMLElement): boolean {
  if (el.offsetParent === null) return false;
  const style = window.getComputedStyle(el);
  return style.visibility !== 'hidden' && style.display !== 'none';
}

function resolveScope(target: HTMLElement): HTMLElement {
  const dialog = target.closest<HTMLElement>('[role="dialog"]');
  if (dialog) return dialog;

  const explicit = target.closest<HTMLElement>('[data-enter-scope]');
  if (explicit) return explicit;

  const form = target.closest<HTMLElement>('form');
  if (form) return form;

  const main = target.closest<HTMLElement>('main');
  if (main) return main;

  return document.body;
}

function findPrimaryAction(scope: HTMLElement): HTMLButtonElement | null {
  const submitBtn = scope.querySelector<HTMLButtonElement>('button[type="submit"]:not([disabled])');
  if (submitBtn && isVisible(submitBtn)) return submitBtn;

  const primaryButtons = Array.from(
    scope.querySelectorAll<HTMLButtonElement>('button[data-primary-action="true"]:not([disabled])')
  ).filter(isVisible);

  if (primaryButtons.length > 0) {
    return primaryButtons[primaryButtons.length - 1];
  }

  return null;
}

function focusControl(el: HTMLElement) {
  el.focus();
  if (el instanceof HTMLInputElement && SELECTABLE_INPUT_TYPES.has(el.type || 'text')) {
    try {
      el.select();
    } catch {
      // Neki tipovi inputa ne podržavaju select() u svim browserima
    }
  }
}

/**
 * Globalna desktop navigacija za masovni unos podataka (ERP ergonomija):
 * - Enter: prelazi sa trenutnog polja na sljedeće polje i selektuje tekst radi brzog prepisivanja
 * - Shift+Enter: vraća fokus na prethodno polje
 * - Ctrl+Enter: pokreće primarnu akciju (Sačuvaj / Potvrdi) iz bilo kojeg polja u formi ili dijalogu
 */
export function useDesktopEnterNavigation() {
  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key !== 'Enter') return;
      if (e.defaultPrevented || e.isComposing || e.altKey || e.metaKey) return;

      const target = e.target;
      if (!(target instanceof HTMLElement)) return;
      if (target.closest('[data-enter-ignore="true"]')) return;

      // Ctrl+Enter: brza potvrda / snimanje iz bilo kojeg polja (uključujući textarea)
      if (e.ctrlKey) {
        const isEditable =
          target instanceof HTMLInputElement ||
          target instanceof HTMLSelectElement ||
          target instanceof HTMLTextAreaElement;
        if (!isEditable) return;

        const scope = resolveScope(target);
        const primary = findPrimaryAction(scope);
        if (primary) {
          e.preventDefault();
          primary.click();
        }
        return;
      }

      // Textarea zadržava prirodni Enter (novi red)
      if (target instanceof HTMLTextAreaElement) return;

      const isNavigableInput =
        target instanceof HTMLInputElement && !NON_NAVIGABLE_INPUT_TYPES.has((target.type || 'text').toLowerCase());
      const isNavigableSelect = target instanceof HTMLSelectElement;

      if (!isNavigableInput && !isNavigableSelect) return;

      const scope = resolveScope(target);
      const controls = Array.from(scope.querySelectorAll<HTMLElement>(FIELD_SELECTOR)).filter(isVisible);
      const idx = controls.indexOf(target);
      if (idx === -1) return;

      // Shift+Enter: nazad na prethodno polje
      if (e.shiftKey) {
        if (idx > 0) {
          e.preventDefault();
          focusControl(controls[idx - 1]);
        }
        return;
      }

      // Enter: naprijed na sljedeće polje
      if (idx < controls.length - 1) {
        e.preventDefault();
        focusControl(controls[idx + 1]);
        return;
      }

      // Posljednje polje u formi/dijalogu
      const enclosingForm = target.closest('form');
      if (enclosingForm && enclosingForm.dataset.enterSubmit === 'true') {
        // Login / promjena lozinke — dopusti direktno slanje forme
        return;
      }

      const primary = findPrimaryAction(scope);
      if (primary) {
        e.preventDefault();
        primary.focus();
      }
    };

    document.addEventListener('keydown', handleKeyDown);
    return () => document.removeEventListener('keydown', handleKeyDown);
  }, []);
}
