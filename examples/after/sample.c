#include <stdio.h>

long total(long left, long right) {
    return left + right;
}

int main(void) {
    const long result = total(20, 30);
    printf("total: %ld\n", result);
    return 0;
}
