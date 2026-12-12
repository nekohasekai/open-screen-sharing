package libsharing

/*
#include <signal.h>
#include <stddef.h>

// Go's c-archive runtime installs handlers for these synchronous faults in
// runtime.sigInstallGoHandler. PLCrashReporter 1.12.2 resets them to SIG_DFL
// before writing its report and re-raising the signal (PLCrashReporter.m,
// signal_handler_callback). Restore the Go action before sigreturn so the
// original fault can enter sigpanic with its original machine context.
static const int go_fault_signals[] = {SIGSEGV, SIGBUS, SIGFPE};
static struct sigaction go_actions[NSIG];
static struct sigaction reporter_actions[NSIG];

static void save_go_actions(void) {
	for (size_t i = 0; i < sizeof(go_fault_signals) / sizeof(go_fault_signals[0]); i++) {
		int sig = go_fault_signals[i];
		sigaction(sig, NULL, &go_actions[sig]);
	}
}

static void crash_handler(int sig, siginfo_t *info, void *context) {
	reporter_actions[sig].sa_sigaction(sig, info, context);
	sigaction(sig, &go_actions[sig], NULL);
}

static void install_crash_actions(void) {
	for (size_t i = 0; i < sizeof(go_fault_signals) / sizeof(go_fault_signals[0]); i++) {
		int sig = go_fault_signals[i];
		struct sigaction action;
		if (!(go_actions[sig].sa_flags & SA_SIGINFO) || sigaction(sig, NULL, &action) != 0 ||
		    !(action.sa_flags & SA_SIGINFO) || action.sa_handler == SIG_DFL || action.sa_handler == SIG_IGN ||
		    action.sa_sigaction == go_actions[sig].sa_sigaction)
			continue;
		reporter_actions[sig] = action;
		action.sa_sigaction = crash_handler;
		sigaction(sig, &action, NULL);
	}
}
*/
import "C"

func PrepareCrashSignalHandlers() {
	C.save_go_actions()
}

func ReinstallCrashSignalHandlers() {
	C.install_crash_actions()
}
