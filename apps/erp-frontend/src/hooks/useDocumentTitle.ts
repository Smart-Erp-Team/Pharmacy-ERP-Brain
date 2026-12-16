import { useEffect } from 'react';

export function useDocumentTitle(label: string) {
  useEffect(() => {
    const previous = document.title;
    document.title = label + ' · ForgeERP';
    return () => {
      document.title = previous;
    };
  }, [label]);
}
