import { useCallback, useEffect, useState } from 'react';
import type { Api } from '../../lib/api';
import { loadState, UNREAD_POLL_MS } from '../../lib/chat';

/**
 * How many messages of the others the administrator has not read, looked at again every half minute while signed in, and when
 * asked (the messaging page marks messages read). A failed look keeps the last number: the badge is a courtesy.
 */
export function useUnread(api: Api, active: boolean): [unread: number, refresh: () => void] {
  const [unread, setUnread] = useState(0);
  const refresh = useCallback(() => {
    loadState(api).then(
      (state) => setUnread(state.unread),
      () => undefined,
    );
  }, [api]);

  useEffect(() => {
    if (!active) {
      return undefined;
    }
    refresh();
    const timer = globalThis.setInterval(refresh, UNREAD_POLL_MS);
    return () => globalThis.clearInterval(timer);
  }, [active, refresh]);

  return [active ? unread : 0, refresh];
}
