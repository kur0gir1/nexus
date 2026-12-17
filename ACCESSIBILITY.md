# Accessibility Statement

NEXUS is built with native Windows 11 **WinUI 3 / Fluent Design** controls to integrate cleanly with Windows assistive technologies and user display preferences.

## Standards and Design Commitments

- **Keyboard navigation:** All navigation items, toggles, pickers, sliders, expanders, confirmation dialogs, and action buttons are reachable and operable by keyboard (`Tab`, `Shift+Tab`, arrow keys, `Enter`, `Space`, `Esc`) without mouse-only traps.
- **Screen reader & UI Automation support:** Controls use semantic WinUI elements, explicit `AutomationProperties.Name` labels where icon-only or unlabeled inputs appear, and `AutomationProperties.LiveSetting="Polite"` for dynamic status announcements. Automated desktop smoke tests (`tests/integration/smoke.ps1`) exercise navigation through Windows UI Automation.
- **Color, contrast, and themes:** NEXUS supports **System**, **Light**, and **Dark** themes via `{ThemeResource}` tokens (including custom vector charts such as `Trend.xaml`), respects Windows **High Contrast** themes, and never communicates warnings or device states with color alone (text labels always accompany status indicators).
- **Text scaling and responsive layouts:** Layouts use scrollable containers and adaptive grids to avoid clipping at supported window sizes and high DPI scaling.
- **Reduced motion and safe dialogs:** Avoids distracting animations or endlessly spinning loaders; displays explicit loading, unavailable, stale, disconnected, and error states. Confirmation dialogs default to the safe/cancel action (`ContentDialogButton.Close`) for destructive or risky changes.

## Known Areas Under Ongoing Audit

- Full manual screen-reader (Narrator / NVDA) walkthrough, high-contrast theme verification, and 150%–200% DPI scaling audit are tracked in [tests/integration/windows.md](tests/integration/windows.md).

## Reporting Accessibility Issues

If any view, control, or workflow in NEXUS is difficult to use with keyboard navigation, screen readers, magnification, or high contrast, please open an issue describing:

- The page and control name
- Assistive technology and Windows 11 build/DPI scaling used
- Expected vs. observed behavior
