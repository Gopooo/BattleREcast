/* Python autonome pour Android. Usage : launcher <stdlib.zip> <dossier> <script.py> [arguments]
   Les applications Android ont un filtre d'appels systeme : un appel qu'il ne connait pas tue le
   programme (SIGSYS). musl essaie d'abord les appels recents (clock_gettime64...) puis les anciens
   si le noyau repond ENOSYS : on transforme donc ce signal en ENOSYS. */
#define _GNU_SOURCE
#include <Python.h>
#include <errno.h>
#include <signal.h>
#include <string.h>
#include <sys/prctl.h>
#include <ucontext.h>

static void unknown_syscall(int sig, siginfo_t *info, void *context) {
    ucontext_t *c = context;
    (void)sig; (void)info;
#if defined(__arm__)
    c->uc_mcontext.arm_r0 = -ENOSYS;
#elif defined(__i386__)
    c->uc_mcontext.gregs[REG_EAX] = -ENOSYS;
#endif
}

int main(int argc, char **argv) {
    struct sigaction action;
    memset(&action, 0, sizeof action);
    action.sa_sigaction = unknown_syscall;
    action.sa_flags = SA_SIGINFO | SA_NODEFER | SA_RESTART;
    sigaction(SIGSYS, &action, NULL);
    if (argc < 4) { fprintf(stderr, "usage: %s stdlib.zip folder script.py\n", argv[0]); return 2; }

    PyPreConfig pre;
    PyPreConfig_InitIsolatedConfig(&pre);
    pre.utf8_mode = 1;
    PyStatus status = Py_PreInitialize(&pre);
    if (PyStatus_Exception(status)) Py_ExitStatusException(status);

    PyConfig config;
    PyConfig_InitIsolatedConfig(&config);
    config.site_import = 0;
    config.buffered_stdio = 0;
    config.write_bytecode = 0;
    config.install_signal_handlers = 1;
    config.module_search_paths_set = 1;
#define CHECK(x) status = (x); if (PyStatus_Exception(status)) Py_ExitStatusException(status)
    wchar_t *zip = Py_DecodeLocale(argv[1], NULL), *folder = Py_DecodeLocale(argv[2], NULL);
    CHECK(PyWideStringList_Append(&config.module_search_paths, zip));
    CHECK(PyWideStringList_Append(&config.module_search_paths, folder));
    CHECK(PyConfig_SetString(&config, &config.home, folder));
    CHECK(PyConfig_SetString(&config, &config.executable, zip));
    CHECK(PyConfig_SetBytesArgv(&config, argc - 2, argv + 2));
    CHECK(PyConfig_SetBytesString(&config, &config.run_filename, argv[3]));
    config.parse_argv = 0;
    CHECK(Py_InitializeFromConfig(&config));
    PyConfig_Clear(&config);
    return Py_RunMain();
}
