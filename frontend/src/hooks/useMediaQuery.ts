import { useSyncExternalStore } from 'react';

/** true enquanto a media query casa (ex.: '(max-width: 899px)'). Atualiza ao girar o aparelho. */
export function useMediaQuery(query: string) {
  return useSyncExternalStore(
    (onChange) => {
      const list = window.matchMedia(query);
      list.addEventListener('change', onChange);
      return () => list.removeEventListener('change', onChange);
    },
    () => window.matchMedia(query).matches,
    () => false,
  );
}
