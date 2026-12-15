import { getLocales } from 'expo-localization';

import { en, type I18nKey } from './en';
import { uk } from './uk';

export type { I18nKey } from './en';
export type Lang = 'en' | 'uk';

/** UI language follows the device: Ukrainian for `uk`, English otherwise. */
function detect(): Lang {
  try {
    const code = getLocales()[0]?.languageCode?.toLowerCase();
    return code === 'uk' ? 'uk' : 'en';
  } catch {
    return 'en';
  }
}

export const lang: Lang = detect();
export const locale = lang === 'uk' ? 'uk-UA' : 'en-US';

type Params = Record<string, string | number | null | undefined>;

function pluralSuffix(n: number): 'one' | 'few' | 'many' | 'other' {
  if (lang === 'uk') {
    const m10 = n % 10;
    const m100 = n % 100;
    if (m10 === 1 && m100 !== 11) return 'one';
    if (m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14)) return 'few';
    return 'many';
  }
  return n === 1 ? 'one' : 'other';
}

const dict = (lang === 'uk' ? uk : {}) as Record<string, string | undefined>;
const base = en as Record<string, string | undefined>;

function lookup(key: string): string | undefined {
  return dict[key] ?? base[key];
}

function interpolate(template: string, params?: Params) {
  if (!params) return template;
  return template.replace(/\{(\w+)\}/g, (_, k: string) => {
    const v = params[k];
    return v === undefined || v === null ? '' : String(v);
  });
}

/**
 * Translate a key. With a numeric `count` param, picks the plural form
 * (`key_one` / `key_few` / `key_many` / `key_other`) for the current language.
 */
export function t(key: I18nKey | (string & {}), params?: Params): string {
  let template: string | undefined;
  const count = params?.count;
  if (typeof count === 'number') {
    const suffix = pluralSuffix(Math.abs(count));
    template = lookup(`${key}_${suffix}`) ?? lookup(`${key}_other`) ?? lookup(`${key}_many`);
  }
  template ??= lookup(key) ?? key;
  return interpolate(template, params);
}

/** `t()` that returns `undefined` for keys that don't exist (for server-provided codes). */
export function tMaybe(key: string, params?: Params): string | undefined {
  const count = params?.count;
  const plural = typeof count === 'number' ? (lookup(`${key}_${pluralSuffix(Math.abs(count))}`) ?? lookup(`${key}_other`)) : undefined;
  const template = plural ?? lookup(key);
  return template === undefined ? undefined : interpolate(template, params);
}

export const isKnownKey = (key: string): key is I18nKey => key in base;
