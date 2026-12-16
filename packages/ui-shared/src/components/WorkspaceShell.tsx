import { useEffect, useRef, useState, type PropsWithChildren, type ReactNode } from 'react';
import { useMediaQuery, useTheme } from '@mui/material';
import {
  AppBar,
  Box,
  Divider,
  Drawer,
  List,
  ListItem,
  ListItemButton,
  ListItemText,
  Stack,
  Toolbar,
  Typography
} from '@mui/material';
import { designTokens } from '../theme/theme';
import { Avatar } from './Avatar';
import { Icon, type IconName } from './Icon';
import { SemanticIconButton } from './IconButton';
import { StatusChip, type ChipTone } from './StatusChip';
import { Text } from './Text';
import { ContentContainer } from './Layout';
import { CommandPalette, type CommandPaletteLabels } from './CommandPalette';

export interface WorkspaceNavItem {
  key: string;
  label: string;
  path: string;
  icon?: IconName;
  badge?: ReactNode;
}

export interface WorkspaceNavGroup {
  key: string;
  label?: string;
  items: WorkspaceNavItem[];
}

export interface WorkspaceUser {
  name: string;
  secondary?: string;
}

export interface WorkspaceShellProps extends PropsWithChildren {
  brand: string;
  navigation: WorkspaceNavGroup[];
  currentPath: string;
  onNavigate: (path: string) => void;
  user?: WorkspaceUser | null;
  userActions?: ReactNode;
  context?: ReactNode;
  headerActions?: ReactNode;
  connection?: { label: string; tone: ChipTone };
  footer?: ReactNode;
  navigationLabel: string;
  openNavigationLabel: string;
  closeNavigationLabel: string;
  skipNavigationLabel: string;
  contentMaxWidth?: number | string;
  commandPaletteLabels?: CommandPaletteLabels;
}

function isActivePath(itemPath: string, currentPath: string) {
  if (itemPath === '/') return currentPath === '/';
  return currentPath === itemPath || currentPath.startsWith(`${itemPath}/`);
}

export function WorkspaceShell({
  brand,
  navigation,
  currentPath,
  onNavigate,
  user,
  userActions,
  context,
  headerActions,
  connection,
  footer,
  navigationLabel,
  openNavigationLabel,
  closeNavigationLabel,
  skipNavigationLabel,
  contentMaxWidth,
  commandPaletteLabels,
  children
}: WorkspaceShellProps) {
  const theme = useTheme();
  const desktop = useMediaQuery(theme.breakpoints.up('lg'));
  const topbarHeight = designTokens.layout.topbarHeight;
  const mainRef = useRef<HTMLElement>(null);
  const [mobileNavigation, setMobileNavigation] = useState({ open: false, path: currentPath });
  const [commandOpen, setCommandOpen] = useState(false);
  useEffect(() => {
    if (!commandPaletteLabels) return;
    const onKeyDown = (event: KeyboardEvent) => {
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
        event.preventDefault();
        setCommandOpen(true);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [commandPaletteLabels]);
  const mobileOpen = mobileNavigation.open && mobileNavigation.path === currentPath;
  const setMobileOpen = (open: boolean) => setMobileNavigation({ open, path: currentPath });
  const allItems = navigation.flatMap(group => group.items);
  const activePath = allItems
    .filter(item => isActivePath(item.path, currentPath))
    .sort((left, right) => right.path.length - left.path.length)[0]?.path;
  const activeItem = allItems.find(item => item.path === activePath);
  const activeGroup = navigation.find(group => group.items.some(item => item.path === activePath));
  const breadcrumb = [...new Set([activeGroup?.label, activeItem?.label].filter(Boolean))].join(' / ');

  const navigate = (path: string) => {
    setMobileOpen(false);
    if (path !== currentPath) onNavigate(path);
  };

  const navigationList = (
    <Box component="nav" aria-label={navigationLabel} sx={{ display: 'flex', flexDirection: 'column', height: '100%', bgcolor: designTokens.color.navBackground, color: designTokens.color.navText }}>
      <Toolbar sx={{ px: 2.5, height: topbarHeight, minHeight: `${topbarHeight}px !important` }}>
        <Stack direction="row" spacing={1.25} alignItems="center" sx={{ minWidth: 0 }}>
          <Box sx={{ width: 32, height: 32, borderRadius: designTokens.radius.sm, display: 'grid', placeItems: 'center', bgcolor: designTokens.color.navIndicator, color: designTokens.color.navBackground, flexShrink: 0 }}>
            <Icon name="agent" sx={{ color: 'inherit', fontSize: 19 }} />
          </Box>
          <Box>
            <Typography component="div" sx={{ fontFamily: designTokens.font.display, fontSize: '1rem', fontWeight: 600, letterSpacing: '-0.025em', lineHeight: 1.15, whiteSpace: 'nowrap' }}>{brand}</Typography>
            <Typography component="div" sx={{ fontSize: '.625rem', color: designTokens.color.navTextMuted, letterSpacing: '.04em', mt: 0.25 }}>OPERATIONS WORKSPACE</Typography>
          </Box>
        </Stack>
      </Toolbar>
      <Divider sx={{ borderColor: designTokens.color.navBorder }} />
      <Box sx={{ flex: 1, overflowY: 'auto', px: 1.5, py: 2 }}>
        <Stack spacing={1.5}>
          {navigation.map(group => (
            <Stack key={group.key} spacing={0.5}>
              {group.label ? <Text variant="overline" sx={{ px: 1.5, color: designTokens.color.navTextMuted, fontSize: '.6875rem', letterSpacing: '.04em' }}>{group.label}</Text> : null}
              <List disablePadding>
                {group.items.map(item => {
                  const selected = item.path === activePath;
                  return (
                    <ListItem key={item.key} disablePadding sx={{ display: 'block' }}>
                      <ListItemButton
                        component="a"
                        href={item.path}
                        selected={selected}
                        aria-current={selected ? 'page' : undefined}
                        onClick={event => { event.preventDefault(); navigate(item.path); }}
                        sx={{
                          minHeight: 36,
                          mb: 2,
                          px: 1.25,
                          gap: 1.25,
                          color: designTokens.color.navTextMuted,
                          borderRadius: designTokens.radius.sm,
                          transition: `background-color ${designTokens.motion.fast} ${designTokens.motion.easing}, color ${designTokens.motion.fast} ${designTokens.motion.easing}, transform ${designTokens.motion.fast} ${designTokens.motion.easing}`,
                          '&:hover': { transform: 'translateX(2px)', bgcolor: designTokens.color.navSurface, color: designTokens.color.navText },
                          '&.Mui-selected': { bgcolor: designTokens.color.navActive, color: designTokens.color.navText, boxShadow: `inset 2px 0 0 ${designTokens.color.navIndicator}`, '&:hover': { bgcolor: designTokens.color.navActive } },
                          '& .MuiListItemIcon-root': { color: 'inherit', minWidth: 20 },
                          '& .MuiListItemText-primary': { color: 'inherit', fontSize: '.8125rem', fontWeight: selected ? 600 : 500, letterSpacing: '-.005em' }
                        }}
                      >
                        {item.icon ? <Icon name={item.icon} sx={{ fontSize: 17 }} /> : null}
                        <ListItemText primary={item.label} />
                        {item.badge}
                      </ListItemButton>
                    </ListItem>
                  );
                })}
              </List>
            </Stack>
          ))}
        </Stack>
      </Box>
      {(footer || user) ? (
        <>
          <Divider sx={{ borderColor: designTokens.color.navBorder }} />
          <Stack sx={{ p: 1.5, gap: 1 }}>
            {footer}
            {user ? (
              <Stack direction="row" spacing={1.25} alignItems="center" sx={{ minWidth: 0, p: 1.25, borderRadius: designTokens.radius.sm, bgcolor: designTokens.color.navSurface }}>
                <Avatar name={user.name} size="small" status="Active" />
                <Stack sx={{ minWidth: 0 }}>
                  <Text sx={{ color: designTokens.color.navText, fontSize: '.8125rem', fontWeight: 600, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{user.name}</Text>
                  {user.secondary ? <Text variant="caption" sx={{ color: designTokens.color.navTextMuted, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{user.secondary}</Text> : null}
                </Stack>
              </Stack>
            ) : null}
          </Stack>
        </>
      ) : null}
    </Box>
  );

  return (
    <Box sx={{ display: 'flex', minHeight: '100vh', bgcolor: 'background.default' }}>
      <Box
        component="a"
        href="#main-content"
        onClick={event => {
          event.preventDefault();
          mainRef.current?.focus();
        }}
        sx={{ position: 'fixed', left: 16, top: -80, zIndex: theme.zIndex.modal + 1, bgcolor: 'primary.main', color: 'primary.contrastText', px: 2, py: 1, borderRadius: 1, '&:focus-visible': { top: 12 } }}
      >
        {skipNavigationLabel}
      </Box>
      {desktop ? (
        <Drawer
          variant="permanent"
          sx={{
            width: designTokens.layout.sidebarWidth,
            flexShrink: 0,
            '& .MuiDrawer-paper': {
              width: designTokens.layout.sidebarWidth,
              boxSizing: 'border-box',
              borderRight: 0,
              '& .MuiButtonBase-root.Mui-focusVisible, & .MuiButtonBase-root:focus-visible': { outlineColor: designTokens.color.focusDark }
            }
          }}
        >
          {navigationList}
        </Drawer>
      ) : (
        <Drawer
          variant="temporary"
          open={mobileOpen}
          onClose={() => setMobileOpen(false)}
          ModalProps={{ keepMounted: true }}
          PaperProps={{
            sx: {
              width: 288,
              bgcolor: designTokens.color.navBackground,
              borderRight: 0,
              '& .MuiButtonBase-root.Mui-focusVisible, & .MuiButtonBase-root:focus-visible': { outlineColor: designTokens.color.focusDark }
            }
          }}
        >
          <Box sx={{ display: 'flex', justifyContent: 'flex-end', p: 1 }}>
            <SemanticIconButton label={closeNavigationLabel} onClick={() => setMobileOpen(false)} sx={{ color: designTokens.color.navTextMuted, '&:hover': { bgcolor: designTokens.color.navSurface, color: designTokens.color.navText } }}>
              <Icon name="close" />
            </SemanticIconButton>
          </Box>
          {navigationList}
        </Drawer>
      )}
      <AppBar
        position="fixed"
        color="inherit"
        elevation={0}
        sx={{
          left: { lg: designTokens.layout.sidebarWidth },
          width: { lg: `calc(100% - ${designTokens.layout.sidebarWidth}px)` },
          height: topbarHeight,
          bgcolor: designTokens.color.canvas,
          borderBottomColor: designTokens.color.borderSubtle
        }}
      >
        <Toolbar sx={{ height: topbarHeight, minHeight: `${topbarHeight}px !important`, gap: 1.25, px: { xs: 1, sm: 2.5 }, overflow: 'hidden', flexWrap: 'nowrap' }}>
          {!desktop ? (
            <SemanticIconButton label={openNavigationLabel} edge="start" onClick={() => setMobileOpen(true)} sx={{ flexShrink: 0 }}>
              <Icon name="menu" />
            </SemanticIconButton>
          ) : null}
          {!desktop ? (
            <Text sx={{ minWidth: 0, flexShrink: 1, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap', fontWeight: 700, fontSize: '.9375rem', letterSpacing: '-.02em' }}>
              {brand}
            </Text>
          ) : null}
          <Box sx={{ flex: '1 1 auto', minWidth: 0, display: { xs: 'none', sm: 'flex' }, alignItems: 'center', gap: 1, overflow: 'hidden', whiteSpace: 'nowrap' }}>
            <Stack direction="row" spacing={1.25} alignItems="center" sx={{ minWidth: 0 }}>
            <Box aria-hidden="true" sx={{ width: 6, height: 6, borderRadius: '50%', bgcolor: designTokens.color.primary, flexShrink: 0 }} />
              <Text variant="caption" sx={{ color: designTokens.color.textSecondary, overflow: 'hidden', textOverflow: 'ellipsis', fontWeight: 600 }}>{breadcrumb}</Text>
              {context ? <Divider orientation="vertical" flexItem sx={{ height: 12, my: 'auto', borderColor: designTokens.color.borderDefault }} /> : null}
              {context ? <Box sx={{ minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis' }}>{context}</Box> : null}
            </Stack>
          </Box>
          {commandPaletteLabels ? (
            <Stack direction="row" spacing={1} alignItems="center" sx={{ flexShrink: 0 }}>
              <SemanticIconButton label={commandPaletteLabels.search} onClick={() => setCommandOpen(true)} sx={{ display: { xs: 'none', sm: 'inline-flex' } }}><Icon name="search" /></SemanticIconButton>
              <Box component="button" type="button" onClick={() => setCommandOpen(true)} aria-label={commandPaletteLabels.search} sx={{ display: { xs: 'flex', sm: 'none' }, width: 40, height: 40, alignItems: 'center', justifyContent: 'center', border: 0, bgcolor: 'transparent', color: 'text.secondary', borderRadius: 1 }}><Icon name="search" /></Box>
            </Stack>
          ) : null}
          {connection ? <StatusChip tone={connection.tone} label={connection.label} sx={{ mr: 0.5, flexShrink: 0, display: { xs: 'none', sm: 'inline-flex' } }} /> : null}
          <Stack
            direction="row"
            spacing={1}
            alignItems="center"
            sx={{
              ml: 'auto',
              minWidth: 0,
              flexShrink: 1,
              flexWrap: 'nowrap',
              overflowX: 'auto',
              px: 0.5,
              mx: -0.5,
              scrollbarWidth: 'none',
              whiteSpace: 'nowrap',
              '&::-webkit-scrollbar': { display: 'none' },
              '& > *': { flexShrink: 0 }
            }}
          >
            {headerActions ? <Stack direction="row" spacing={1} alignItems="center" sx={{ flexShrink: 0, flexWrap: 'nowrap', whiteSpace: 'nowrap' }}>{headerActions}</Stack> : null}
            {userActions ? <Stack direction="row" spacing={1} alignItems="center" sx={{ flexShrink: 0, flexWrap: 'nowrap', whiteSpace: 'nowrap' }}>{userActions}</Stack> : null}
          </Stack>
        </Toolbar>
      </AppBar>
      <Box ref={mainRef} component="main" id="main-content" tabIndex={-1} sx={{ flexGrow: 1, minWidth: 0, mt: `${topbarHeight}px`, bgcolor: designTokens.color.background }}>
        <ContentContainer maxWidth={contentMaxWidth}>{children}</ContentContainer>
      </Box>
      {commandPaletteLabels && commandOpen ? <CommandPalette open items={allItems} labels={commandPaletteLabels} onClose={() => setCommandOpen(false)} onNavigate={navigate} /> : null}
    </Box>
  );
}
