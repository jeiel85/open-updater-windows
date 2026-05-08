---
name: Professional Windows 11 Light
colors:
  surface: '#f9f9f9'
  surface-dim: '#dadada'
  surface-bright: '#f9f9f9'
  surface-container-lowest: '#ffffff'
  surface-container-low: '#f3f3f3'
  surface-container: '#eeeeee'
  surface-container-high: '#e8e8e8'
  surface-container-highest: '#e2e2e2'
  on-surface: '#1a1c1c'
  on-surface-variant: '#404752'
  inverse-surface: '#2f3131'
  inverse-on-surface: '#f1f1f1'
  outline: '#717783'
  outline-variant: '#c0c7d4'
  surface-tint: '#0060ab'
  primary: '#005faa'
  on-primary: '#ffffff'
  primary-container: '#0078d4'
  on-primary-container: '#ffffff'
  inverse-primary: '#a3c9ff'
  secondary: '#5f5e5e'
  on-secondary: '#ffffff'
  secondary-container: '#e4e2e1'
  on-secondary-container: '#656464'
  tertiary: '#974700'
  on-tertiary: '#ffffff'
  tertiary-container: '#bc5b00'
  on-tertiary-container: '#ffffff'
  error: '#ba1a1a'
  on-error: '#ffffff'
  error-container: '#ffdad6'
  on-error-container: '#93000a'
  primary-fixed: '#d3e3ff'
  primary-fixed-dim: '#a3c9ff'
  on-primary-fixed: '#001c39'
  on-primary-fixed-variant: '#004883'
  secondary-fixed: '#e4e2e1'
  secondary-fixed-dim: '#c8c6c6'
  on-secondary-fixed: '#1b1c1c'
  on-secondary-fixed-variant: '#474747'
  tertiary-fixed: '#ffdbc8'
  tertiary-fixed-dim: '#ffb689'
  on-tertiary-fixed: '#311300'
  on-tertiary-fixed-variant: '#743500'
  background: '#f9f9f9'
  on-background: '#1a1c1c'
  surface-variant: '#e2e2e2'
typography:
  display:
    fontFamily: Inter
    fontSize: 40px
    fontWeight: '600'
    lineHeight: 52px
    letterSpacing: -0.02em
  headline-lg:
    fontFamily: Inter
    fontSize: 32px
    fontWeight: '600'
    lineHeight: 40px
    letterSpacing: -0.01em
  headline-md:
    fontFamily: Inter
    fontSize: 24px
    fontWeight: '600'
    lineHeight: 32px
  title-lg:
    fontFamily: Inter
    fontSize: 20px
    fontWeight: '500'
    lineHeight: 28px
  body-lg:
    fontFamily: Inter
    fontSize: 16px
    fontWeight: '400'
    lineHeight: 24px
  body-md:
    fontFamily: Inter
    fontSize: 14px
    fontWeight: '400'
    lineHeight: 20px
  label-md:
    fontFamily: Inter
    fontSize: 12px
    fontWeight: '500'
    lineHeight: 16px
    letterSpacing: 0.02em
  label-sm:
    fontFamily: Inter
    fontSize: 11px
    fontWeight: '600'
    lineHeight: 14px
    letterSpacing: 0.05em
rounded:
  sm: 0.25rem
  DEFAULT: 0.5rem
  md: 0.75rem
  lg: 1rem
  xl: 1.5rem
  full: 9999px
spacing:
  unit: 4px
  xs: 4px
  sm: 8px
  md: 16px
  lg: 24px
  xl: 32px
  gutter: 16px
  margin: 24px
---

## Brand & Style

The brand personality of this design system is rooted in reliability, precision, and modern professionalism. It is tailored for high-stakes Point of Sale (POS) environments where clarity and speed are paramount. 

The design style follows a **Corporate / Modern** approach with **Mica** influences. It prioritizes a "clean and airy" aesthetic, utilizing semi-transparent layered effects and a restrained color palette to reduce cognitive load. The UI evokes a sense of trust and institutional stability, moving away from consumer-grade playfulness toward a focused, utilitarian elegance.

## Colors

This design system utilizes a "Mica Light" palette, emphasizing depth through subtle tonal shifts rather than vibrant hues.

- **Primary:** Windows Blue (#0078D4) is used for call-to-action elements, active states, and focus indicators.
- **Surface Strategy:** Backgrounds utilize a dual-tone approach. The main application backdrop is Light Grey (#F3F3F3), while interactive containers and content cards use Pure White (#FFFFFF) to create a clear visual hierarchy.
- **Borders:** A consistent, low-contrast border (#E5E5E5) is applied to all container elements to define boundaries without adding visual noise.
- **Functional Colors:** Success and Error states use muted, professional variants of green and red to maintain the sophisticated atmosphere.

## Typography

This design system uses **Inter** exclusively to ensure maximum legibility across various screen resolutions, specifically for POS hardware. 

The typographic hierarchy is structured to guide the eye through transactional data. Headlines use a semi-bold weight for immediate recognition, while body text maintains a generous line height (1.5x) to prevent eye fatigue during extended use. Label styles are used for metadata and secondary information, often appearing in a slightly tighter tracking or capitalized format to differentiate from primary content.

## Layout & Spacing

This design system employs a **Fixed Grid** philosophy for desktop POS interfaces and a **Fluid Grid** for mobile tablets. The layout is based on an 8px spacing rhythm (4px base unit) to ensure perfect alignment of UI elements.

Standard layouts should utilize a 12-column system with 16px gutters. Elements are padded generously to accommodate touch interaction in POS settings, ensuring that hit targets for buttons and list items never fall below 44px in height. Margins are kept at a minimum of 24px from the screen edge to provide the "airy" feel central to the design system.

## Elevation & Depth

Visual hierarchy is achieved through **Tonal Layers** and **Ambient Shadows**. 

1. **Base Layer:** The application background (#F3F3F3).
2. **Content Layer:** White (#FFFFFF) surfaces with an 8px corner radius and a 1px subtle border (#E5E5E5).
3. **Elevated Layer:** For modals or popovers, a soft, diffused shadow is used (0px 4px 12px rgba(0, 0, 0, 0.08)). 

The "Mica" effect is simulated by using high-transparency overlays (background-blur: 20px) on top-level navigation bars or sidebars, allowing a subtle hint of the underlying background colors to bleed through, which creates a sense of spatial awareness and modern depth.

## Shapes

The shape language is strictly defined by an **8px (0.5rem)** radius for standard components like buttons, input fields, and cards. This "Rounded" approach balances the technical precision of the POS environment with the approachable aesthetic of Windows 11. Large containers like main content areas may use a `rounded-lg` (16px) radius for a more distinct structural separation.

## Components

- **Buttons:** Primary buttons use the Windows Blue fill with white text. Secondary buttons use a white background with a #E5E5E5 border. All buttons have an 8px radius and a 1px bottom shadow to feel "pressable."
- **Input Fields:** Pure white background, #E5E5E5 border, and an 8px radius. On focus, the border transitions to 2px Windows Blue.
- **Cards:** Used for grouping transactional data. Cards feature a white background, subtle border, and no shadow unless hovered.
- **Lists:** POS line items should use a subtle zebra-striping or a 1px bottom border. Selected items use a light blue tint (#E1F0FF) with a 4px Windows Blue vertical indicator on the left edge.
- **Chips:** Used for status (e.g., "Paid," "Pending"). Chips have a neutral light grey background with #424242 text to maintain the "sophisticated, neutral" look.
- **Data Tables:** High-density with Inter 14px text. Headers are sticky and use a slightly darker grey (#EBEBEB) to provide a structural anchor.