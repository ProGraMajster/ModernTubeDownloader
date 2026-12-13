#include <Python.h>
#include <fcntl.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <signal.h>
#include <sys/prctl.h>
#include <time.h>
#include <unistd.h>

static int parent_death_receipt = -1;

static void parent_gone(int signal_number, siginfo_t *info, void *context) {
    (void)context;
    int receipt[] = { signal_number, info ? info->si_pid : 0 };
    if (parent_death_receipt >= 0) (void)write(parent_death_receipt, receipt, sizeof(receipt));
    kill(0, SIGKILL);
}

static void check(PyStatus status, PyConfig *config) {
    if (PyStatus_Exception(status)) {
        PyConfig_Clear(config);
        Py_ExitStatusException(status);
    }
}

static void append_path(PyConfig *config, const char *home, const char *suffix) {
    char *path = NULL;
    if (asprintf(&path, "%s/%s", home, suffix) < 0) exit(71);
    wchar_t *wide = Py_DecodeLocale(path, NULL);
    free(path);
    if (wide == NULL) exit(71);
    PyStatus status = PyWideStringList_Append(&config->module_search_paths, wide);
    PyMem_RawFree(wide);
    check(status, config);
}

int main(int argc, char **argv) {
    if (argc != 4 || setpgid(0, 0) != 0) return 70;
    const char *operation = getenv("MTD_POC_OPERATION_ID");
    const char *launcher = getenv("MTD_POC_LAUNCHER_TID");
    const char *owner = getenv("MTD_POC_OWNER_PID");
    if (!operation || strspn(operation, "0123456789abcdef") != 32 || strlen(operation) != 32 ||
        !launcher || !owner) return 70;
    long tid = strtol(launcher, NULL, 10);
    long parent = strtol(owner, NULL, 10);
    if (tid <= 1 || parent <= 1 || getppid() != parent) return 70;
    parent_death_receipt = open(".worker-parent-death", O_WRONLY | O_CREAT | O_EXCL | O_CLOEXEC, 0600);
    if (parent_death_receipt < 0) return 70;
    struct sigaction action = { .sa_sigaction = parent_gone, .sa_flags = SA_SIGINFO };
    sigemptyset(&action.sa_mask);
    if (sigaction(SIGTERM, &action, NULL) != 0 || prctl(PR_SET_PDEATHSIG, SIGTERM, 0, 0, 0) != 0) return 70;
    if (getppid() != parent) parent_gone(SIGTERM, NULL, NULL);
    printf("{\"event\":\"worker\",\"pid\":%ld,\"ppid\":%ld,\"pgid\":%ld,\"launcherTid\":%ld,\"operationId\":\"%s\"}\n",
           (long)getpid(), parent, (long)getpgrp(), tid, operation);
    fflush(stdout);

    PyConfig config;
    struct timespec begin, finish;
    clock_gettime(CLOCK_MONOTONIC, &begin);
    PyConfig_InitIsolatedConfig(&config);
    config.parse_argv = 0;
    config.install_signal_handlers = 1;
    config.write_bytecode = 0;
    config.buffered_stdio = 0;
    config.module_search_paths_set = 1;
    check(PyConfig_SetBytesArgv(&config, argc, argv), &config);
    check(PyConfig_SetBytesString(&config, &config.home, argv[1]), &config);
    check(PyConfig_SetBytesString(&config, &config.program_name, argv[0]), &config);
    append_path(&config, argv[1], "lib/python3.14");
    append_path(&config, argv[1], "lib/python3.14/lib-dynload");
    append_path(&config, argv[1], "packages");
    append_path(&config, argv[1], ".");
    check(Py_InitializeFromConfig(&config), &config);
    PyConfig_Clear(&config);
    clock_gettime(CLOCK_MONOTONIC, &finish);
    long long elapsed = (finish.tv_sec - begin.tv_sec) * 1000LL + (finish.tv_nsec - begin.tv_nsec) / 1000000LL;
    printf("{\"event\":\"python-initialized\",\"durationMs\":%lld}\n", elapsed);
    fflush(stdout);

    int result = PyRun_SimpleString("import poc_worker\npoc_worker.main()");
    int finalized = Py_FinalizeEx();
    return result == 0 && finalized == 0 ? 0 : 1;
}
