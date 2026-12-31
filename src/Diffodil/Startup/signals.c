// macOS keeps the flags of a signal's action when a process starts another program, but not the handler. Node, Bun and the
// coding agents built on them leave SA_SIGINFO behind. The .NET runtime pauses its threads with SIGUSR1 and then calls the
// handler that was there before it, which these flags say exists, at address 0. This runs before the runtime starts.
#include <signal.h>
#include <stddef.h>

__attribute__((constructor)) static void forget_inherited_flags(void) {
    struct sigaction action;
    if (sigaction(SIGUSR1, NULL, &action) == 0 && action.sa_handler == SIG_DFL) {
        struct sigaction plain = {0};
        plain.sa_handler = SIG_DFL;
        sigaction(SIGUSR1, &plain, NULL);
    }
}
