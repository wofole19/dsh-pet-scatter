window.__ModuleLoader__.load({
  id: 'dsh-pet-scatter',
  factory(require) {
    const React = require('react');
    const h = React.createElement;
    const NS = 'pet-scatter';
    const STATUS_URL = '/pet-scatter/status';
    const ACTION_URL = '/pet-scatter/action';

    const zh = {
      title: '大肥鱼碰撞散开',
      on: '已开启',
      off: '已关闭',
      toggleOn: '关闭碰撞散开',
      toggleOff: '开启碰撞散开',
      restore: '一键复原',
      restoring: '复原中…',
      restored: '桌面图标已复原',
      readyHint: '拖动大肥鱼撞图标，或把图标拖给它吃',
      offHint: '开启后，大肥鱼碰到桌面图标会把它们撞散',
      movedPrefix: '已撞散',
      movedSuffix: '个图标',
      eatenPrefix: '肚里装着',
      eatenSuffix: '个图标，马上放气！',
      noPet: '未检测到桌宠位置（请确认 dsh-pet 桌面模式已开启）',
      bridgeMissing: '桌宠位置广播不可用：请重新应用 dsh-pet 桥接补丁并重启 DSH',
      unsupported: '仅支持 Windows 桌面',
      disconnected: '无法连接图标助手',
      loading: '正在连接图标助手…',
      helperError: '图标助手出错，稍后会自动重试',
    };
    const en = {
      title: 'Fish collision scatter',
      on: 'On',
      off: 'Off',
      toggleOn: 'Turn collision scattering off',
      toggleOff: 'Turn collision scattering on',
      restore: 'Restore icons',
      restoring: 'Restoring…',
      restored: 'Desktop icons restored',
      readyHint: 'Drag the fish across icons, or drop an icon on it to feed it',
      offHint: 'When on, the fish knocks desktop icons aside',
      movedPrefix: 'Scattered',
      movedSuffix: 'icons',
      eatenPrefix: 'Carrying',
      eatenSuffix: 'icon(s); about to fart!',
      noPet: 'No pet position yet (is dsh-pet desktop mode running?)',
      bridgeMissing: 'Pet position bridge unavailable: re-apply the dsh-pet bridge patch and restart DSH',
      unsupported: 'Windows desktop only',
      disconnected: 'Cannot reach the icon helper',
      loading: 'Connecting to the icon helper…',
      helperError: 'Icon helper error; retrying automatically',
    };

    const barStyle = {
      display: 'flex',
      alignItems: 'center',
      justifyContent: 'center',
      flexWrap: 'wrap',
      gap: '8px',
      padding: '2px 6px',
      fontSize: '12px',
      lineHeight: '20px',
      color: 'var(--dsw-alias-label-secondary)',
      userSelect: 'none',
    };
    const dotStyle = (color) => ({
      width: '7px',
      height: '7px',
      borderRadius: '50%',
      background: color,
      flex: 'none',
      display: 'inline-block',
    });
    const pillStyle = (primary) => ({
      font: 'inherit',
      fontSize: '12px',
      lineHeight: '18px',
      padding: '1px 9px',
      minWidth: '42px',
      textAlign: 'center',
      borderRadius: '999px',
      // Keep the pill transparent: brand-primary / label-primary are near
      // white in this dark theme, so a filled pill hides its own text.
      border: primary ? '1px solid var(--dsw-alias-label-primary)' : '1px solid var(--dsw-alias-border-l2)',
      background: 'transparent',
      color: 'var(--dsw-alias-label-primary)',
      cursor: 'pointer',
      opacity: 1,
    });
    const linkButtonStyle = {
      font: 'inherit',
      fontSize: '12px',
      lineHeight: '18px',
      padding: '1px 8px',
      borderRadius: '999px',
      border: '1px dashed var(--dsw-alias-border-l2)',
      background: 'transparent',
      color: 'var(--dsw-alias-label-primary)',
      cursor: 'pointer',
    };

    return {
      inject: ['slots', 'locale'],
      apply(ctx) {
        ctx.effect(() => ctx.locale.register(NS, 'zh', zh));
        ctx.effect(() => ctx.locale.register(NS, 'en', en));

        function Control() {
          const t = ctx.locale.bind(NS);
          const [info, setInfo] = React.useState(null);
          const [busy, setBusy] = React.useState('');
          const [failed, setFailed] = React.useState(false);
          const [note, setNote] = React.useState('');
          const alive = React.useRef(true);
          const noteTimer = React.useRef(0);

          // Re-render when the language changes.
          React.useSyncExternalStore(
            (cb) => ctx.locale.subscribe(cb),
            () => ctx.locale.getSnapshot(),
            () => ctx.locale.getSnapshot(),
          );

          const refresh = React.useCallback(async () => {
            try {
              const res = await fetch(STATUS_URL, { cache: 'no-store' });
              if (!res.ok) throw new Error('http ' + res.status);
              const data = await res.json();
              if (alive.current) {
                setInfo(data);
                setFailed(false);
              }
            } catch {
              if (alive.current) setFailed(true);
            }
          }, []);

          React.useEffect(() => {
            alive.current = true;
            void refresh();
            const timer = window.setInterval(refresh, 1500);
            return () => {
              alive.current = false;
              window.clearInterval(timer);
              window.clearTimeout(noteTimer.current);
            };
          }, [refresh]);

          const act = async (action) => {
            if (busy) return;
            setBusy(action);
            setNote('');
            try {
              const res = await fetch(ACTION_URL, {
                method: 'POST',
                headers: { 'content-type': 'application/json' },
                body: JSON.stringify({ action }),
              });
              const data = await res.json();
              if (alive.current) {
                setInfo(data);
                setFailed(false);
                if (action === 'restore') {
                  setNote(t('restored'));
                  window.clearTimeout(noteTimer.current);
                  noteTimer.current = window.setTimeout(() => {
                    if (alive.current) setNote('');
                  }, 2800);
                }
              }
            } catch {
              if (alive.current) setFailed(true);
            } finally {
              if (alive.current) setBusy('');
            }
          };

          if (!info) {
            return h(
              'div',
              { className: 'dsh-pet-scatter-bar', style: barStyle },
              h('span', { style: dotStyle(failed ? 'var(--dsw-alias-state-error-primary)' : 'var(--dsw-alias-state-idle-primary)') }),
              h('span', null, t('title')),
              h('span', null, failed ? t('disconnected') : t('loading')),
            );
          }

          const supported = info.supported !== false;
          const active = !!info.active;
          let stateText;
          if (!supported) stateText = t('unsupported');
          else if (failed) stateText = t('disconnected');
          else if (info.error) stateText = t('helperError');
          else if (info.bridge === 'missing') stateText = t('bridgeMissing');
          else if (!active) stateText = t('offHint');
          else if (!info.petCount) stateText = t('noPet');
          else if (info.eaten > 0) stateText = t('eatenPrefix') + ' ' + info.eaten + ' ' + t('eatenSuffix');
          else if (info.movedCount > 0) stateText = t('movedPrefix') + ' ' + info.movedCount + ' ' + t('movedSuffix');
          else stateText = t('readyHint');

          const dotColor = !supported || failed || info.error
            ? 'var(--dsw-alias-state-error-primary)'
            : active
              ? 'var(--dsw-alias-state-success-primary)'
              : 'var(--dsw-alias-state-idle-primary)';

          return h(
            'div',
            { className: 'dsh-pet-scatter-bar', style: barStyle },
            h('span', { style: dotStyle(dotColor) }),
            h('span', { style: { color: 'var(--dsw-alias-label-primary)', fontWeight: 500 } }, t('title')),
            h(
              'button',
              {
                type: 'button',
                role: 'switch',
                'aria-checked': active,
                'aria-label': active ? t('toggleOn') : t('toggleOff'),
                title: active ? t('toggleOn') : t('toggleOff'),
                disabled: !supported || !!busy,
                onClick: () => void act(active ? 'disable' : 'enable'),
                style: pillStyle(active),
              },
              active ? t('on') : t('off'),
            ),
            h('span', null, note || stateText),
            h(
              'button',
              {
                type: 'button',
                disabled: !supported || !!busy || !active,
                onClick: () => void act('restore'),
                style: { ...linkButtonStyle, opacity: !supported || busy || !active ? 0.45 : 1 },
              },
              busy === 'restore' ? t('restoring') : t('restore'),
            ),
          );
        }

        ctx.slots.inject('conversation.composer.dock', () =>
          ctx.slots.register(
            {
              name: 'conversation.composer.dock',
              id: 'dsh-pet-scatter',
              order: 90,
            },
            Control,
          ),
        );
      },
    };
  },
});
