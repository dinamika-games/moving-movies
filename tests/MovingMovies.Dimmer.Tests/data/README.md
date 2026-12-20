# Test data

`recorder-session.jsonl`: what the recorder sent to the dimmer in its first 10 seconds,
one message per line, in order: the hello, its log, pings, and the poses of every frame
(some with `info`). Recorded from the spike's recorder in headless Chrome, with a fake
camera playing `../../MovingMovies.Vision.Tests/data/astronaut_640x480.png` moving up and
down, paired with this dimmer. The hello's token was replaced by the bytes 0, 1, …, 15
(`AAECAwQFBgcICQoLDA0ODw`), and the dimmer's address in the log by 192.168.1.23.
