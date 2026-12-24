The KDL 2.0.0 test cases of kdl-org (https://github.com/kdl-org/kdl, `tests/test_cases`, commit
89c1087d5e7f530de328f18b6a0fad54ca8ea227), unchanged, under their license (LICENSE.md,
CC BY-SA 4.0). `KdlTests` reads every `input/*.kdl`: a name ending `_fail` must be refused,
any other must read and print (in the suite's normalized form) exactly as `expected_kdl/<name>`.
