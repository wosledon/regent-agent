import { useEffect } from 'react';
import { useLocation } from 'react-router-dom';

export function useHashSectionScroll(contentKey?: unknown) {
  const { hash } = useLocation();
  useEffect(() => {
    const id = hash.replace(/^#/, '');
    if (!id || typeof document === 'undefined') return;
    let frame = 0;
    const scroll = () => {
      const section = document.getElementById(id);
      if (!section) return false;
      section.scrollIntoView?.({ block: 'start' });
      return true;
    };
    const observer = new MutationObserver(() => {
      if (scroll()) observer.disconnect();
    });
    if (!scroll()) {
      observer.observe(document.body, { childList: true, subtree: true });
      frame = requestAnimationFrame(() => { if (scroll()) observer.disconnect(); });
    }
    return () => {
      cancelAnimationFrame(frame);
      observer.disconnect();
    };
  }, [hash, contentKey]);
}
