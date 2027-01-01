import {
  Activity,
  CalendarClock,
  Cloud,
  CloudCog,
  FileCheck2,
  GitCompareArrows,
  KeyRound,
  Layers,
  RefreshCw,
  ScanBarcode,
  ShieldCheck,
  ShoppingCart,
  Sparkles,
  Store,
  TrendingUp,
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
  { href: '#tour', label: 'Product Tour' },
  { href: '#ai-insights', label: 'AI Insights' },
  { href: '#capabilities', label: 'Capabilities' },
  { href: '#offline-pos', label: 'Offline POS' },
  { href: '#getting-started', label: 'How to Start' },
] as const;

export const HERO_PREVIEW = {
  image: dashboardOverviewShot,
  alt: 'ForgeERP Overview Dashboard showing daily pharmacy sales KPIs, low-stock and expiry alerts, AI Insights shortcuts, and branch sync status',
  width: 1280,
  height: 800,
  windowLabel: 'Central Office · Live',
} as const;

export interface HeroTrustPillar {
  readonly title: string;
  readonly description: string;
  readonly icon: typeof Store;
  readonly iconTone: string;
}

export const HERO_TRUST_PILLARS: readonly HeroTrustPillar[] = [
  {
    title: 'Offline-Safe POS',
    description:
      'Keep ringing up sales and printing receipts when Internet drops.',
    icon: Store,
    iconTone: 'bg-success-soft text-success',
  },
  {
    title: 'Live AI Forecasting',
    description: '14-day demand forecasts and human-reviewed reorder rules.',
    icon: Sparkles,
    iconTone: 'bg-ai-soft text-ai',
  },
  {
    title: 'FEFO Expiry Control',
    description:
      'Sell earliest-expiring batches first with proactive shelf alerts.',
    icon: CalendarClock,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'Code 128 & GS1 Scanning',
    description:
      '58mm / 80mm thermal barcodes and instant GS1 DataMatrix parsing.',
    icon: ScanBarcode,
    iconTone: 'bg-info-soft text-info',
  },
] as const;

export interface LiveAiFeature {
  readonly title: string;
  readonly description: string;
  readonly badgeLabel: string;
  readonly badgeVariant: BadgeVariant;
  readonly icon: typeof TrendingUp;
}

export const LIVE_AI_FEATURES: readonly LiveAiFeature[] = [
  {
    title: '14-Day Demand Forecasts',
    description:
      'Explore 14-day medicine demand trajectories per branch with transparent data-quality notices whenever historical sales are sparse.',
    badgeLabel: 'Live',
    badgeVariant: 'success',
    icon: TrendingUp,
  },
  {
    title: 'Smart Stock-Out & Overstock Alerts',
    description:
      'Surface urgent stock-out risks and excess stock directly on Home, Stock & Batches, and the dedicated AI Insights workspace.',
    badgeLabel: 'Live',
    badgeVariant: 'success',
    icon: Activity,
  },
  {
    title: 'Human-Approved Reorder Proposals',
    description:
      'Inspect every proposed reorder rule update in a Before → After diff review modal before approving or rejecting—AI never auto-writes.',
    badgeLabel: 'Human Review',
    badgeVariant: 'ai',
    icon: GitCompareArrows,
  },
] as const;

export const AI_ROADMAP_ITEM = {
  badgeLabel: 'Roadmap',
  title: 'Automated Purchase Order Drafting — Roadmap',
  description:
    'Planned next: supplier purchase order drafts built from approved forecasts, gated behind the same explicit human sign-off. Not active yet.',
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
      'Start here as a pharmacy owner or administrator to configure branches, staff accounts, your medicine catalog, and AI Insights.',
    targetNodeLabel: 'Sign in on Central Office',
    targetBadgeVariant: 'info',
    icon: CloudCog,
    steps: [
      {
        number: '1',
        title: 'Get your Organization Code',
        description:
          'Use the unique Organization Code provided during onboarding (for example, MEDCARE). Share it with your whole team.',
      },
      {
        number: '2',
        title: 'Sign into Central Office',
        description:
          'Click Sign in, confirm Central Office is selected, and enter your Organization Code, username, and password.',
      },
      {
        number: '3',
        title: 'Create branches and staff roles',
        description:
          'Open Team & Branches to add pharmacy locations and grant Admin, Pharmacist, or Cashier access with the 2-step wizard.',
      },
      {
        number: '4',
        title: 'Build your catalog and review AI rules',
        description:
          'Add medicines with Box / Strip / Tablet units, scan GS1 barcodes, set prices, and review live AI Insights reorder proposals.',
      },
    ],
  },
  {
    id: 'branch-pc',
    tabLabel: 'Branch PC (Offline POS)',
    title: 'Connect a branch counter computer to sell offline',
    subtitle:
      'Enroll each pharmacy branch PC once so cashiers can check out customers at full speed—even when the branch Internet goes down.',
    targetNodeLabel: 'Run on Branch Computer',
    targetBadgeVariant: 'success',
    icon: KeyRound,
    steps: [
      {
        number: '1',
        title: 'Generate a Device Activation Code',
        description:
          'In Central Office, open Team & Branches → Branches, locate the branch, and issue a 15-minute single-use activation code.',
      },
      {
        number: '2',
        title: 'Open Activate Branch Terminal',
        description:
          'On the branch counter computer, click Activate Terminal on this page or on the sign-in screen to switch to Branch Terminal.',
      },
      {
        number: '3',
        title: 'Paste the code and activate',
        description:
          'Enter the one-time activation code and confirm. Keep the browser open while the terminal downloads your branch workspace securely.',
      },
      {
        number: '4',
        title: 'Automatic sync and credential refresh',
        description:
          'Catalog prices, staff logins, stock batches, and recent sales download automatically with resilient credential refresh enabled.',
      },
    ],
  },
  {
    id: 'staff',
    tabLabel: 'Cashier & Pharmacist',
    title: 'Daily sign-in for pharmacists and cashiers',
    subtitle:
      'Know which workspace to pick at the start of every shift and how account lockout protection keeps pharmacy records safe.',
    targetNodeLabel: 'Central Office or Branch Terminal',
    targetBadgeVariant: 'neutral',
    icon: UserCheck,
    steps: [
      {
        number: '1',
        title: 'Pick the right workspace on sign-in',
        description:
          'Choose Branch Terminal at the counter for POS sales, returns, and stock adjustments. Choose Central Office for AI Insights and catalog work.',
      },
      {
        number: '2',
        title: 'Enter your Organization Code and login',
        description:
          'Type your Organization Code, username, and personal password. Use the visibility toggle to verify your password before signing in.',
      },
      {
        number: '3',
        title: 'Watch for the 5-attempt temporary lockout',
        description:
          'After 5 incorrect passwords, the account locks briefly to protect pharmacy data. Wait for the countdown timer before trying again.',
      },
      {
        number: '4',
        title: 'Reset or update passwords safely',
        description:
          'Admins can reset passwords in Team & Branches → Login Accounts, or you can update your own password anytime from Change password.',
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
    headline: 'Spot daily sales, stock risks, and sync health in seconds',
    summary:
      'The calm Home screen opens right after sign-in with four daily KPI cards, Smart Stock Alerts linked to AI Insights, and an action-only Needs Attention strip.',
    image: dashboardOverviewShot,
    alt: 'ForgeERP Overview Dashboard displaying daily sales metrics, low-stock alerts, expiry notices, and quick action buttons',
    callouts: [
      {
        number: '1',
        title: 'Four calm daily KPI cards',
        description:
          'Track today’s sales, monthly revenue, low stock, and expiring batches with direct links straight to filtered branch screens.',
      },
      {
        number: '2',
        title: 'Focused Needs Attention strip',
        description:
          'Surfaces only urgent Pending Refunds, Blocked Sync Updates, and Pending AI Approvals—zero clutter on quiet shifts.',
      },
      {
        number: '3',
        title: 'Live AI Insights & Quick Actions',
        description:
          'Jump straight into Central Office AI Insights (/ai) or daily tasks while one compact status pill tracks branch sync health.',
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
      'No complex IT scripts. Paste a one-time activation code generated in Central Office to enroll a branch counter terminal with resilient sync and automatic credential refresh.',
    image: branchActivationShot,
    alt: 'ForgeERP Activate Branch Terminal screen showing the 3-step setup guide and device activation code input field',
    callouts: [
      {
        number: '1',
        title: 'Guided 3-step setup strip',
        description:
          'Clearly tracks progress from generating the activation code in Central Office to signing in offline at the counter.',
      },
      {
        number: '2',
        title: 'Single-use code & automatic refresh',
        description:
          'Codes expire after 15 minutes and enroll the terminal with automatic runtime credential refresh for uninterrupted sync.',
      },
      {
        number: '3',
        title: 'Collapsed advanced server settings',
        description:
          'Custom server addresses stay neatly tucked away unless your IT team needs to point to a custom local host.',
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
      'Maintain one shared medicine catalog across every branch with searchable categories, instant GS1 barcode scanning, and confirmed Deactivate / Restore controls.',
    image: productsCatalogShot,
    alt: 'ForgeERP Products catalog table alongside the expandable category tree and barcode search bar',
    callouts: [
      {
        number: '1',
        title: '15-second multi-unit setup',
        description:
          'Add medicines fast with Box → Strip → Tablet unit math, selling prices, and expiry tracking enabled by default.',
      },
      {
        number: '2',
        title: 'GS1 DataMatrix barcode scanning',
        description:
          'Scan or paste GS1 barcodes to extract GTIN-14, EAN-13, batch number, and expiry date automatically.',
      },
      {
        number: '3',
        title: 'Confirmed Deactivate / Restore',
        description:
          'Filter Active, Inactive, or All records cleanly and confirm every Deactivate or Restore action to protect catalog history.',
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
      'Two focused daily tabs—Stock & Batches with FEFO ordering and AI risk signals, plus task-first Adjust Stock—while full audit tools live cleanly in Audit & Settings.',
    image: inventoryFefoShot,
    alt: 'ForgeERP Stock & Batches screen expanded to show batch expiry dates, alert filters, and on-hand quantities',
    callouts: [
      {
        number: '1',
        title: 'Earliest-expiry-first (FEFO) batches',
        description:
          'Expand any medicine to review batches sorted by earliest expiry alongside live AI stock-risk insights in Central Office.',
      },
      {
        number: '2',
        title: 'Two focused daily tabs',
        description:
          'Switch cleanly between Stock & Batches and task-first Adjust Stock with guided opening, inbound, and outbound actions.',
      },
      {
        number: '3',
        title: 'GS1 auto-fill & batch picker',
        description:
          'Scan barcodes to auto-fill lot and expiry details, pick existing sellable batches, and keep a complete movement log.',
      },
    ],
  },
  {
    id: 'pos',
    tabLabel: 'POS & Offline Sync',
    badgeLabel: '1-Screen Quick POS',
    badgeVariant: 'success',
    headline: 'Ring up customers fast with Code 128 receipts — even offline',
    summary:
      'Scan GS1 barcodes straight into the cart, check out with exact cash shortcuts, and print crisp 58mm or 80mm Code 128 linear thermal receipts on Branch Terminal.',
    image: posCheckoutShot,
    alt: 'ForgeERP 1-screen Quick POS showing direct-to-cart medicine lookup, live cart totals, Hold Sale, and Pay & Print actions',
    callouts: [
      {
        number: '1',
        title: 'Direct-to-cart GS1 scanning',
        description:
          'Every hardware scan or click adds straight to the live basket with real-time branch stock warnings and zero extra steps.',
      },
      {
        number: '2',
        title: 'Code 128 thermal receipts (58mm / 80mm)',
        description:
          'Print sharp black-on-white receipts on 80mm or 58mm rolls with scannable 1D Code 128 invoice barcodes and quick-cash keys.',
      },
      {
        number: '3',
        title: 'Resilient offline queue & auto-sync',
        description:
          'Keep selling when the branch Internet drops; saved invoices sync automatically with duplicate protection and credential refresh.',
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
      'Manage Completed Sales, Held & Cancelled orders, and Returns & Refunds in one unified hub with scannable Code 128 return receipts and safe stock dispositions.',
    image: salesReturnsShot,
    alt: 'ForgeERP unified Sales & Returns hub showing the Returns & Refunds tab, refund status badges, and search filters',
    callouts: [
      {
        number: '1',
        title: 'Unified Sales & Returns hub',
        description:
          'Move cleanly between Completed Sales, Held & Cancelled, and Returns & Refunds using clickable blue document numbers.',
      },
      {
        number: '2',
        title: 'Safe Restock, Quarantine, or Scrap',
        description:
          'Route returned stock to the right disposition so expired or damaged packs never re-enter sellable shelves.',
      },
      {
        number: '3',
        title: 'Server-checked refund balances',
        description:
          'Tracks remaining refundable amounts automatically and prints Code 128 return receipts so cashiers never over-refund.',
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
      'FEFO lot tracking, near-expiry alerts, quarantine or scrap dispositions, and non-lot item support.',
    statusLabel: 'Live',
    statusVariant: 'success',
    icon: CalendarClock,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'Offline-First Cashier POS',
    description:
      'Scan GS1 DataMatrix barcodes, sell without Internet, and print 58mm or 80mm Code 128 thermal receipts.',
    statusLabel: 'Live',
    statusVariant: 'success',
    icon: ShoppingCart,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'Multi-Unit Catalog & Pricing',
    description:
      'Sell by Box, Strip, or Tablet with automatic unit math and confirmed Deactivate / Restore soft-delete.',
    statusLabel: 'Live',
    statusVariant: 'success',
    icon: Layers,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'Multi-Branch & Staff Permissions',
    description:
      'Role-based access for Admin, Pharmacist, and Cashier with branch scoping and instant session revocation.',
    statusLabel: 'Live',
    statusVariant: 'success',
    icon: ShieldCheck,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'Complete Stock & Sync Audit',
    description:
      'Tamper-proof stock movement ledger, weighted-average costing, and Central Office sync conflict review.',
    statusLabel: 'Live',
    statusVariant: 'success',
    icon: FileCheck2,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'Live AI Forecasting & Proposals',
    description:
      '14-day demand forecasts, smart stock alerts, and human-approved Before → After reorder rule proposals.',
    statusLabel: 'Live',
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
      'Configure branches, staff roles, medicines, Box / Strip / Tablet prices, and review live AI Insights from one central workspace.',
    icon: CloudCog,
  },
  {
    stepNumber: '2',
    heading: 'Activate Branch Terminals',
    description:
      'Issue a 15-minute single-use code to enroll each branch counter PC with automatic history download and credential refresh.',
    icon: KeyRound,
  },
  {
    stepNumber: '3',
    heading: 'Sell Offline & Auto-Sync',
    description:
      'Ring up sales and process returns locally at full speed. Queued records sync safely back to Central Office as soon as you reconnect.',
    icon: RefreshCw,
  },
] as const;

export const RUNTIME_COMPARISON = [
  {
    title: 'When to sign into Central Office',
    subtitle: 'Best for owners, admins, and multi-branch pharmacists',
    badgeLabel: 'Central Office',
    badgeVariant: 'info' as BadgeVariant,
    accentBorderClass: 'border-t-primary',
    icon: Cloud,
    iconTone: 'bg-primary-soft text-primary',
    points: [
      'Managing branches, staff accounts, and confirmed Active / Inactive status.',
      'Maintaining medicines, GS1 barcodes, Box / Strip / Tablet units, and prices.',
      'Reviewing live AI Insights: 14-day demand forecasts, alerts, and reorder proposals.',
      'Comparing multi-branch sales, stock audit logs, and issuing terminal activation codes.',
    ],
  },
  {
    title: 'When to sign into Branch Terminal',
    subtitle: 'Best for cashiers and pharmacists working at a branch counter',
    badgeLabel: 'Branch Terminal',
    badgeVariant: 'success' as BadgeVariant,
    accentBorderClass: 'border-t-success',
    icon: Store,
    iconTone: 'bg-success-soft text-success',
    points: [
      'Scanning GS1 barcodes, completing fast checkouts, and printing Code 128 receipts.',
      'Processing invoice-linked customer returns and settling cash refunds.',
      'Posting opening balances and physical shelf stock adjustments locally.',
      'Continuing sales during Internet outages—queued invoices sync automatically.',
    ],
  },
] as const;

export const OFFLINE_RESILIENCE_FAQ = {
  icon: WifiOff,
  title: 'What happens when the branch Internet goes down?',
  description:
    'Nothing stops at the counter. Cashiers keep scanning GS1 barcodes, printing 58mm / 80mm Code 128 receipts, and processing returns on the Branch Terminal using its local database. Every invoice is stored safely with duplicate protection and syncs back to Central Office automatically with credential refresh once connectivity returns—zero lost invoices.',
} as const;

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
      'Walk through branches, staff roles, catalog units, AI Insights, and daily cashier sign-in below.',
  },
] as const;
