import {
  ArrowLeftRight,
  CalendarClock,
  Cloud,
  CloudCog,
  FileCheck2,
  KeyRound,
  Layers,
  RefreshCw,
  ShieldCheck,
  ShoppingCart,
  Sparkles,
  Store,
  UserCheck,
  WifiOff,
} from 'lucide-react';
import type { BadgeVariant } from '../../../components/ui/Badge';
import branchActivationShot from '../../../assets/landing/branch-activation.webp';
import dashboardOverviewShot from '../../../assets/landing/dashboard-overview.webp';
import inventoryFefoShot from '../../../assets/landing/inventory-fefo.webp';
import posCheckoutShot from '../../../assets/landing/pos-checkout.webp';
import productsCatalogShot from '../../../assets/landing/products-catalog.webp';
import salesReturnsShot from '../../../assets/landing/sales-returns.webp';

export interface LandingNavLink {
  readonly href: string;
  readonly label: string;
}

export const LANDING_NAV_LINKS: readonly LandingNavLink[] = [
  { href: '#getting-started', label: 'Getting Started' },
  { href: '#tour', label: 'Product Tour' },
  { href: '#capabilities', label: 'Capabilities' },
  { href: '#offline-pos', label: 'Offline POS' },
  { href: '#ai-readiness', label: 'AI Readiness' },
] as const;

export const HERO_PREVIEW = {
  image: dashboardOverviewShot,
  alt: 'ForgeERP Overview Dashboard showing daily pharmacy sales KPIs, low-stock and expiry alerts, and branch sync status',
  width: 1280,
  height: 800,
  highlights: [
    {
      title: 'Live Sales & Alerts',
      description: 'Track revenue, low stock, and expiring lots at a glance.',
      icon: CalendarClock,
      iconTone: 'bg-primary-soft text-primary',
    },
    {
      title: 'Offline-Ready POS',
      description: 'Every branch counter keeps selling if the Internet drops.',
      icon: Store,
      iconTone: 'bg-success-soft text-success',
    },
    {
      title: 'Smart Reporting Ready',
      description:
        'Clean sales and stock history today; smart forecasts coming soon.',
      icon: Sparkles,
      iconTone: 'bg-ai-soft text-ai',
    },
  ],
} as const;

export interface OnboardingStep {
  readonly number: string;
  readonly title: string;
  readonly description: string;
}

export interface GettingStartedTrack {
  readonly id: string;
  readonly tabLabel: string;
  readonly title: string;
  readonly subtitle: string;
  readonly targetNodeLabel: string;
  readonly targetBadgeVariant: BadgeVariant;
  readonly icon: typeof CloudCog;
  readonly steps: readonly OnboardingStep[];
}

export const GETTING_STARTED_TRACKS: readonly GettingStartedTrack[] = [
  {
    id: 'owner',
    tabLabel: 'Owner / Admin (Central Office)',
    title: 'Set up your pharmacy chain in Central Office',
    subtitle:
      'Start here as a pharmacy owner or administrator to configure branches, staff accounts, and your shared medicine catalog.',
    targetNodeLabel: 'Sign in on Central Office',
    targetBadgeVariant: 'info',
    icon: CloudCog,
    steps: [
      {
        number: '1',
        title: 'Get your Organization Code',
        description:
          'Use the unique Organization Code provided during onboarding (for example, MEDCARE). Keep it handy for your whole team.',
      },
      {
        number: '2',
        title: 'Sign into Central Office',
        description:
          'Click Sign in, make sure Central Office is selected, and enter your Organization Code, username, and password.',
      },
      {
        number: '3',
        title: 'Create branches and staff roles',
        description:
          'Open Team & Branches to add each pharmacy location, register staff, and grant Admin, Pharmacist, or Cashier login access with our 2-step wizard.',
      },
      {
        number: '4',
        title: 'Build your catalog and reorder rules',
        description:
          'Add medicines with Box / Strip / Tablet units, scan GS1 barcodes, set selling prices, and configure low-stock alerts per branch.',
      },
    ],
  },
  {
    id: 'branch-pc',
    tabLabel: 'Branch PC (Offline POS)',
    title: 'Connect a branch counter computer to sell offline',
    subtitle:
      'Link each pharmacy branch PC once so cashiers can check out customers at full speed—even when the branch Internet goes down.',
    targetNodeLabel: 'Run on Branch Computer',
    targetBadgeVariant: 'success',
    icon: KeyRound,
    steps: [
      {
        number: '1',
        title: 'Generate a Device Activation Code',
        description:
          'On Central Office, open Team & Branches → Branches, find the pharmacy location, and issue a 15-minute single-use activation code.',
      },
      {
        number: '2',
        title: 'Open Activate Branch Terminal',
        description:
          'On the branch counter computer, click Activate Terminal on this homepage or on the sign-in screen to switch to Branch Terminal.',
      },
      {
        number: '3',
        title: 'Paste the token and activate',
        description:
          'Enter the one-time token and confirm. Keep the browser open while the terminal downloads your branch setup securely.',
      },
      {
        number: '4',
        title: 'Automatic history download completes',
        description:
          'Products, prices, staff logins, stock batches, and recent sales history sync automatically so the counter is ready offline.',
      },
    ],
  },
  {
    id: 'staff',
    tabLabel: 'Cashier & Pharmacist',
    title: 'Daily sign-in for pharmacists and cashiers',
    subtitle:
      'Know which workspace to pick at the start of every shift and what to do if an account gets temporarily locked.',
    targetNodeLabel: 'Central Office or Branch Terminal',
    targetBadgeVariant: 'neutral',
    icon: UserCheck,
    steps: [
      {
        number: '1',
        title: 'Pick the right workspace on the sign-in page',
        description:
          'Choose Branch Terminal at the pharmacy counter for sales, returns, and stock adjustments. Choose Central Office for multi-branch review and catalog work.',
      },
      {
        number: '2',
        title: 'Enter your Organization Code and login',
        description:
          'Type your Organization Code, username, and personal password. Use the eye icon to double-check your password before signing in.',
      },
      {
        number: '3',
        title: 'Watch for the 5-attempt temporary lockout',
        description:
          'After 5 incorrect passwords, the account locks briefly to protect pharmacy data. Wait for the countdown timer to finish before trying again.',
      },
      {
        number: '4',
        title: 'Ask an Admin if you forgot your password',
        description:
          'Admins can issue a fresh password from Team & Branches → Login Accounts, or you can update your own password anytime from Change password.',
      },
    ],
  },
] as const;

export interface ModuleTourItem {
  readonly id: string;
  readonly tabLabel: string;
  readonly badgeLabel: string;
  readonly badgeVariant: BadgeVariant;
  readonly headline: string;
  readonly summary: string;
  readonly image: string;
  readonly alt: string;
  readonly callouts: readonly OnboardingStep[];
}

export const MODULE_TOUR_ITEMS: readonly ModuleTourItem[] = [
  {
    id: 'dashboard',
    tabLabel: 'Overview Dashboard',
    badgeLabel: 'Central Office & Branch Terminal',
    badgeVariant: 'info',
    headline: 'Spot daily sales, shortages, and sync health in seconds',
    summary:
      'The calm Home screen opens right after sign-in with four clear hero KPI cards, a conditional Needs Attention strip, and one-click shortcuts.',
    image: dashboardOverviewShot,
    alt: 'ForgeERP Overview Dashboard displaying daily sales metrics, low-stock alerts, expiry notices, and quick action buttons',
    callouts: [
      {
        number: '1',
        title: 'Four calm daily KPI cards',
        description:
          'See today’s sales, monthly revenue, low stock, and expiring batches with direct links straight to filtered views.',
      },
      {
        number: '2',
        title: 'Needs Attention strip',
        description:
          'Highlights held sales and pending refunds only when action is actually needed—zero clutter on quiet shifts.',
      },
      {
        number: '3',
        title: 'Calm status menu & Quick Actions',
        description:
          'One compact status pill keeps connection and sync details handy while role-aware buttons launch your next task.',
      },
    ],
  },
  {
    id: 'activation',
    tabLabel: 'Branch Activation',
    badgeLabel: 'One-Time Setup',
    badgeVariant: 'success',
    headline: 'Bind a branch PC with a single 15-minute code',
    summary:
      'No complicated installers or IT scripts. Paste the one-time activation code generated in Central Office to prepare a branch terminal for offline selling.',
    image: branchActivationShot,
    alt: 'ForgeERP Activate Branch Terminal screen showing the 3-step setup guide and device activation code input field',
    callouts: [
      {
        number: '1',
        title: 'Guided 3-step setup strip',
        description:
          'Clearly shows progress from generating the activation code in Central Office to signing in offline.',
      },
      {
        number: '2',
        title: 'Single-use encrypted activation code',
        description:
          'Codes expire after 15 minutes and can only be activated once to keep branch data safe.',
      },
      {
        number: '3',
        title: 'Optional advanced server settings',
        description:
          'Custom server addresses stay neatly collapsed unless your IT team needs to change them.',
      },
    ],
  },
  {
    id: 'catalog',
    tabLabel: 'Catalog & GS1 Barcodes',
    badgeLabel: 'Central Office',
    badgeVariant: 'info',
    headline: 'Organize medicines by Box, Strip, and Tablet prices',
    summary:
      'Manage one clean medicine catalog across every pharmacy branch with category trees, multi-unit pricing, and automatic GS1 barcode parsing.',
    image: productsCatalogShot,
    alt: 'ForgeERP Products catalog table alongside the expandable category tree and barcode search bar',
    callouts: [
      {
        number: '1',
        title: '15-second medicine setup',
        description:
          'Add medicines fast with six essentials, expiry tracking on by default, and top-down Box → Strip → Tablet unit math.',
      },
      {
        number: '2',
        title: 'GS1 DataMatrix barcode support',
        description:
          'Scan or paste Egyptian GS1 barcodes to extract GTIN-14, EAN-13, batch, and expiry automatically.',
      },
      {
        number: '3',
        title: 'Searchable category tree',
        description:
          'Filter medicines quickly by therapeutic group with smooth instant search and auto-expanding parent categories.',
      },
    ],
  },
  {
    id: 'inventory',
    tabLabel: 'Expiry Inventory',
    badgeLabel: 'Stock & Adjust',
    badgeVariant: 'success',
    headline: 'Sell the earliest-expiring batch first with zero guesswork',
    summary:
      'Built around two simple daily tabs—Stock & Batches with quick alert filters, and task-first Adjust Stock—while deeper audit tools stay neatly in Audit & Settings.',
    image: inventoryFefoShot,
    alt: 'ForgeERP Stock & Batches screen expanded to show batch expiry dates, alert filters, and on-hand quantities',
    callouts: [
      {
        number: '1',
        title: 'Earliest-expiry-first sorting',
        description:
          'Expand any medicine to inspect batches ordered by earliest expiry so older sellable stock moves out first.',
      },
      {
        number: '2',
        title: 'Two focused daily tabs',
        description:
          'Switch cleanly between Stock & Batches and task-first Adjust Stock with three guided action cards.',
      },
      {
        number: '3',
        title: 'Batch-first lot picker & barcode fill',
        description:
          'Adjust stock with searchable medicine lookup, optional collapsed note, and full movement history in Central Office.',
      },
    ],
  },
  {
    id: 'pos',
    tabLabel: 'POS & Offline Sync',
    badgeLabel: '1-Screen Quick POS',
    badgeVariant: 'success',
    headline:
      'Ring up customers in seconds on a single-screen POS built for speed',
    summary:
      'Scan barcodes directly into the cart, pause sales with Hold Sale, and finish with Pay & Print using pre-filled exact cash and Egyptian bill shortcuts.',
    image: posCheckoutShot,
    alt: 'ForgeERP 1-screen Quick POS showing direct-to-cart medicine lookup, live cart totals, Hold Sale, and Pay & Print actions',
    callouts: [
      {
        number: '1',
        title: 'Direct-to-cart barcode scanning',
        description:
          'Every scan or click adds straight to the live sale with instant stock warnings—no extra staging queue step.',
      },
      {
        number: '2',
        title: 'Hold Sale & Held Sales Drawer',
        description:
          'Park a customer’s basket with one click and resume it anytime while keeping the counter moving.',
      },
      {
        number: '3',
        title: 'Pay & Print thermal receipts',
        description:
          'Exact cash comes pre-filled alongside Egyptian quick-cash buttons and crisp 80mm / 58mm thermal receipts.',
      },
    ],
  },
  {
    id: 'returns',
    tabLabel: 'Sales Returns',
    badgeLabel: 'Sales & Returns Hub',
    badgeVariant: 'warning',
    headline: 'Process invoice-linked returns with safe restock decisions',
    summary:
      'Manage Completed Sales, Held & Cancelled orders, and Returns & Refunds in one unified hub with safe Restock, Quarantine, or Scrap decisions.',
    image: salesReturnsShot,
    alt: 'ForgeERP unified Sales & Returns hub showing the Returns & Refunds tab, refund status badges, and search filters',
    callouts: [
      {
        number: '1',
        title: 'One unified Sales & Returns hub',
        description:
          'Jump cleanly between Completed Sales, Held & Cancelled, and Returns & Refunds with consistent blue document links.',
      },
      {
        number: '2',
        title: 'Clear Restock vs. Scrap disposition',
        description:
          'Prevent expired or damaged returns from going back onto the sellable shelf.',
      },
      {
        number: '3',
        title: 'Server-checked refund balance',
        description:
          'Tracks remaining refundable amounts automatically so cashiers never over-refund an invoice.',
      },
    ],
  },
] as const;

export interface CapabilityItem {
  readonly title: string;
  readonly description: string;
  readonly statusLabel: string;
  readonly statusVariant: BadgeVariant;
  readonly icon: typeof CalendarClock;
  readonly iconTone: string;
}

export const LANDING_CAPABILITIES: readonly CapabilityItem[] = [
  {
    title: 'Batch & Expiry Control',
    description:
      'Lot-level tracking, near-expiry alerts, quarantine/scrap dispositions, and non-lot support.',
    statusLabel: 'Live',
    statusVariant: 'success',
    icon: CalendarClock,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'Offline-First Cashier POS',
    description:
      'Continue selling, scanning GS1 DataMatrix barcodes, and processing returns even when Internet drops.',
    statusLabel: 'Live',
    statusVariant: 'success',
    icon: ShoppingCart,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'Multi-Unit Catalog & Pricing',
    description:
      'Sell by Box, Strip, or Tablet with automatic unit pricing and tax snapshots.',
    statusLabel: 'Live',
    statusVariant: 'success',
    icon: Layers,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'Multi-Branch & Staff Permissions',
    description:
      'Role-based staff permissions for Admin, Pharmacist, and Cashier with branch access control and instant sign-out.',
    statusLabel: 'Live',
    statusVariant: 'success',
    icon: ShieldCheck,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'Complete Stock History',
    description:
      'Complete, tamper-proof stock history with weighted-average costing and clear audit logs.',
    statusLabel: 'Live',
    statusVariant: 'success',
    icon: FileCheck2,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'Smart Forecasting & Suggestions',
    description:
      'Smart reporting ready today; demand forecasting and human-approved reorder suggestions are coming soon.',
    statusLabel: 'Coming soon',
    statusVariant: 'ai',
    icon: Sparkles,
    iconTone: 'bg-ai-soft text-ai',
  },
] as const;

export interface WorkflowStepItem {
  readonly stepNumber: string;
  readonly heading: string;
  readonly description: string;
  readonly icon: typeof CloudCog;
}

export const DUAL_RUNTIME_STEPS: readonly WorkflowStepItem[] = [
  {
    stepNumber: '1',
    heading: 'Manage in Central Office',
    description:
      'Add branches, staff accounts, medicines, Box / Strip / Tablet prices, and low-stock rules from one central dashboard.',
    icon: CloudCog,
  },
  {
    stepNumber: '2',
    heading: 'Activate Branch Terminals',
    description:
      'Issue a 15-minute single-use code to link each branch counter PC and download its stock, staff, and sales history.',
    icon: KeyRound,
  },
  {
    stepNumber: '3',
    heading: 'Sell Offline & Auto-Sync',
    description:
      'Ring up sales and process returns locally at full speed. Completed records sync safely back to Central Office as soon as you reconnect.',
    icon: RefreshCw,
  },
] as const;

export const RUNTIME_COMPARISON = [
  {
    title: 'When to sign into Central Office',
    subtitle: 'Best for owners, admins, and multi-branch managers',
    badgeLabel: 'Central Office',
    badgeVariant: 'info' as BadgeVariant,
    icon: Cloud,
    iconTone: 'bg-primary-soft text-primary',
    points: [
      'Creating new branches, employees, and user accounts.',
      'Adding or updating medicines, barcodes, units, and selling prices.',
      'Comparing sales, stock alerts, and returns across all branches.',
      'Issuing device activation codes to connect new counter computers.',
    ],
  },
  {
    title: 'When to sign into Branch Terminal',
    subtitle: 'Best for cashiers and pharmacists working at a branch counter',
    badgeLabel: 'At the Counter',
    badgeVariant: 'success' as BadgeVariant,
    icon: Store,
    iconTone: 'bg-success-soft text-success',
    points: [
      'Scanning medicines and completing everyday cash checkouts.',
      'Processing customer returns and settling cash refunds.',
      'Posting opening balances and physical shelf stock adjustments.',
      'Keep working normally when the branch Internet goes down—sync catches up automatically.',
    ],
  },
] as const;

export const OFFLINE_RESILIENCE_FAQ = {
  icon: WifiOff,
  title: 'What happens when the branch Internet goes down?',
  description:
    'Nothing stops at the counter. Cashiers keep scanning barcodes, printing receipts, and processing returns on the Branch Terminal using the branch’s local database. Every saved sale is stored safely with duplicate protection and syncs back to Central Office automatically once the connection returns.',
} as const;

export const AI_READINESS_HIGHLIGHTS = [
  {
    label: 'Live today',
    text: 'Smart reporting ready with clean sales, inventory, and product history.',
    icon: ArrowLeftRight,
  },
  {
    label: 'Planned AI',
    text: 'Demand forecasting and reorder suggestions reviewed and approved by humans before any draft purchase order is created.',
    icon: Sparkles,
  },
] as const;

export const ONBOARDING_CHECKLIST = [
  {
    number: '1',
    title: 'Prepare your Organization Code',
    description:
      'Use the Organization Code shared with your pharmacy chain when your workspace was created.',
  },
  {
    number: '2',
    title: 'Sign in or activate your first counter PC',
    description:
      'Admins start on Central Office; branch counter computers use a 15-minute Device Activation Code on Branch Terminal.',
  },
  {
    number: '3',
    title: 'Follow the step-by-step setup guide',
    description:
      'Walk through branches, staff roles, catalog units, and daily cashier sign-in below.',
  },
] as const;
