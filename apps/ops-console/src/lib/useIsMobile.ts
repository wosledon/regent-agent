import { useEffect, useState } from 'react';

const mobileBreakpoint = 900;

export function useIsMobile(): boolean {
  const [isMobile, setIsMobile] = useState(() => typeof window !== 'undefined' && window.innerWidth < mobileBreakpoint);
  useEffect(() => {
    const update = () => setIsMobile(window.innerWidth < mobileBreakpoint);
    window.addEventListener('resize', update);
    return () => window.removeEventListener('resize', update);
  }, []);
  return isMobile;
}
