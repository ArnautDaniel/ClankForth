\ mesh.radio - what a radio's actor and the mesh say to each other: a radio is any actor that takes `radio-send`
\ and tells who listens `radio-heard`. mesh.air is one made up; mesh.link one over a connection (ESP-NOW, a serial
\ radio, a socket).
IN: mesh.radio
USING: actors ;

message radio-send ( packet -- )               \ to a radio: these bytes on the air (a string)
message radio-heard ( packet -- )              \ from a radio: these were heard
