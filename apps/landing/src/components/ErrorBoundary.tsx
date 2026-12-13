import { Component, type ErrorInfo, type ReactNode } from "react";

interface ErrorBoundaryProps {
  children: ReactNode;
}

interface ErrorBoundaryState {
  hasError: boolean;
}

export class ErrorBoundary extends Component<ErrorBoundaryProps, ErrorBoundaryState> {
  state: ErrorBoundaryState = { hasError: false };

  static getDerivedStateFromError(): ErrorBoundaryState {
    return { hasError: true };
  }

  componentDidCatch(_error: Error, _info: ErrorInfo): void {
    // Error details remain suppressed from the UI to avoid leaking internals.
  }

  private handleReload = (): void => {
    if (typeof window !== "undefined") {
      window.location.reload();
    }
  };

  render(): ReactNode {
    if (this.state.hasError) {
      return (
        <div
          role="alert"
          className="flex min-h-screen items-center justify-center bg-canvas px-6 py-12 text-ink"
        >
          <div className="max-w-md rounded-2xl border border-line bg-surface p-8 text-center">
            <h1 className="text-xl font-semibold text-ink">
              Unable to display this page
            </h1>
            <p className="mt-3 text-sm leading-6 text-ink-muted">
              An unexpected error occurred while loading the Goldtech service portal showcase. Reload the page to try again.
            </p>
            <button
              type="button"
              onClick={this.handleReload}
              className="mt-6 inline-flex min-h-10 cursor-pointer items-center justify-center rounded-lg bg-brand-strong px-5 text-sm font-semibold text-on-brand hover:bg-brand-hover"
            >
              Reload page
            </button>
          </div>
        </div>
      );
    }

    return this.props.children;
  }
}
