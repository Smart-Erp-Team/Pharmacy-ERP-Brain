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
    tabLabel: 'Owner / Admin (Cloud)',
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
          'Add each pharmacy location under Branches, register staff in Employees, and grant Admin, Pharmacist, or Cashier access in Users.',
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
          'On Central Office, open Branches, find the pharmacy location, and click Get Activation Code to issue a 15-minute single-use code.',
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
        title: 'Pick the right node on the sign-in page',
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
          'Branch or Org Admins can issue a fresh password from Users, or you can update your own password anytime from Change Password.',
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
      'The Overview Dashboard opens right after sign-in, turning today’s sales, low-stock items, and expiring medicines into clickable shortcuts.',
    image: dashboardOverviewShot,
    alt: 'ForgeERP Overview Dashboard displaying daily sales metrics, low-stock alerts, expiry notices, and quick action buttons',
    callouts: [
      {
        number: '1',
        title: 'Click any KPI card to drill in',
        description:
          'Jump straight to today’s invoices, open draft orders, or pending cash refunds with filters already applied.',
      },
      {
        number: '2',
        title: 'Low-stock & near-expiry alerts',
        description:
          'Catch medicines that need restocking or shelf inspection before patients ask for them.',
      },
      {
        number: '3',
        title: 'Role-aware Quick Actions',
        description:
          'Launch New POS Sale, Stock Adjustments, or Manage Products directly from the top bar.',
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
        title: 'Searchable category tree',
        description:
          'Filter medicines quickly by therapeutic group and auto-expand matching parent categories.',
      },
      {
        number: '2',
        title: 'GS1 DataMatrix barcode support',
        description:
          'Scan or paste Egyptian GS1 barcodes to extract GTIN-14, EAN-13, batch, and expiry automatically.',
      },
      {
        number: '3',
        title: 'Clear Base Unit & Sale Price columns',
        description:
          'Review each product’s base dispensing unit, tax rate, and branch reorder rules side by side.',
      },
    ],
  },
  {
    id: 'inventory',
    tabLabel: 'Expiry Inventory',
    badgeLabel: 'Stock & Ledger',
    badgeVariant: 'success',
    headline: 'Sell the earliest-expiring batch first with zero guesswork',
    summary:
      'Expand any product to inspect every shelf batch sorted by earliest expiry first, separate sellable from quarantined stock, and audit every movement.',
    image: inventoryFefoShot,
    alt: 'ForgeERP Inventory Stock Balances table expanded to show batch expiry dates, storage locations, and on-hand quantities',
    callouts: [
      {
        number: '1',
        title: 'Earliest-expiry-first sorting',
        description:
          'Lots appear in earliest-expiry order so older sellable stock moves out first.',
      },
      {
        number: '2',
        title: 'Clean zero-qty lot hiding',
        description:
          'Depleted batches stay tucked away behind a toggle so pharmacists focus on real on-hand stock.',
      },
      {
        number: '3',
        title: 'Preset adjustment reasons & lot picker',
        description:
          'Adjust stock with barcode auto-fill, existing-lot selection, and full ledger traceability.',
      },
    ],
  },
  {
    id: 'pos',
    tabLabel: 'POS & Offline Sync',
    badgeLabel: 'Branch Terminal POS',
    badgeVariant: 'success',
    headline:
      'Ring up customers fast with split-screen cart & live stock checks',
    summary:
      'Cashiers scan medicines on the left, review estimated VAT and totals on the right, and complete cash checkouts even without Internet.',
    image: posCheckoutShot,
    alt: 'ForgeERP split-screen POS screen showing searchable catalog picker, live stock badges, and sticky draft cart',
    callouts: [
      {
        number: '1',
        title: 'Live available stock badges',
        description:
          'See exact on-hand units and get warned immediately before adding more than the shelf holds.',
      },
      {
        number: '2',
        title: 'Split-screen draft cart & VAT preview',
        description:
          'Keep quantities, Box / Strip units, and estimated grand total visible while scanning.',
      },
      {
        number: '3',
        title: 'Create & Checkout fast path',
        description:
          'Jump straight from cart to cash tendered, quick-cash buttons, and printable receipt.',
      },
    ],
  },
  {
    id: 'returns',
    tabLabel: 'Sales Returns',
    badgeLabel: 'Refund Controls',
    badgeVariant: 'warning',
    headline: 'Process invoice-linked returns with safe restock decisions',
    summary:
      'Search returns by invoice number or return code, inspect every returned line’s disposition (Restock, Quarantine, or Scrap), and track cash refunds.',
    image: salesReturnsShot,
    alt: 'ForgeERP Sales Returns screen showing invoice-linked return history, refund status badges, and search filters',
    callouts: [
      {
        number: '1',
        title: 'Instant invoice lookup',
        description:
          'Find returns instantly by typing a return number or searching by invoice number.',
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
