#include <errno.h>
#include <pthread.h>
#include <signal.h>
#include <stdio.h>
#include <stdlib.h>
#include <sys/prctl.h>
#include <sys/wait.h>
#include <unistd.h>

struct test_case {
    int ready[2];
    int exit_launcher;
    pid_t worker;
    pid_t launcher;
};

static void parent_gone(int number) {
    (void)number;
    kill(0, SIGKILL);
}

static void *launch(void *data) {
    struct test_case *test = data;
    test->launcher = gettid();
    test->worker = fork();
    if (test->worker < 0) _exit(70);
    if (test->worker == 0) {
        if (setpgid(0, 0) != 0 || signal(SIGTERM, parent_gone) == SIG_ERR ||
            prctl(PR_SET_PDEATHSIG, SIGTERM, 0, 0, 0) != 0) _exit(71);
        if (write(test->ready[1], "1", 1) != 1) _exit(72);
        usleep(250000);
        _exit(0);
    }
    if (test->exit_launcher) {
        char ready;
        if (read(test->ready[0], &ready, 1) != 1) _exit(73);
    } else {
        usleep(450000);
    }
    return NULL;
}

static int run_case(int exit_launcher) {
    struct test_case test = { .exit_launcher = exit_launcher };
    if (pipe(test.ready) != 0) return 74;
    pthread_t thread;
    if (pthread_create(&thread, NULL, launch, &test) != 0 || pthread_join(thread, NULL) != 0) return 75;
    int status;
    if (waitpid(test.worker, &status, 0) != test.worker) return 76;
    close(test.ready[0]);
    close(test.ready[1]);
    int result = WIFSIGNALED(status) ? 128 + WTERMSIG(status) : WEXITSTATUS(status);
    printf("launcherExitDuringWork=%d parent=%d launcherTid=%d worker=%d workerStatus=%d\n",
           exit_launcher, getpid(), test.launcher, test.worker, result);
    return result == (exit_launcher ? 137 : 0) ? 0 : 77;
}

int main(void) {
    alarm(5);
    int early = run_case(1);
    if (early != 0) return early;
    return run_case(0);
}
