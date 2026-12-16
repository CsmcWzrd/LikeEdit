#include <stdio.h>

int total(int left, int right) {
    return left + right;
}

int main(void) {
    printf("total: %d\n", total(2, 3));
    return 0;
}
